using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HardwareStatsViewer;

/// <summary>
/// Draws the current usage and its history in the style of btop, on a grid of character
/// cells. Text uses the font; boxes and dots are drawn as shapes, because fonts leave gaps
/// between them.
/// </summary>
sealed class TerminalView : FrameworkElement
{
    const int Left = 4; // column where meters and graphs start, after the border and the labels
    const double Padding = 2;
    const int MeterDots = 3; // height of a meter
    const int LongestName = 16;
    const int PairRows = 4; // height of two GPU engines

    const int Minute = 60, Hour = 60 * Minute, Day = 24 * Hour;

    // The most useful ones first; the others are shown where there is room
    static readonly (int Age, string Label)[] AllTicks =
        [(Minute, "1m"), (Hour, "1h"), (Day, "1d"), (5 * Minute, "5m"), (7 * Day, "1w"), (30, "30s"), (5 * Hour, "5h"),
         (15 * Minute, "15m"), (3 * Day, "3d"), (10, "10s"), (14 * Day, "2w"), (21 * Day, "3w")];

    readonly Settings settings;
    readonly History history;
    readonly Typeface typeface;
    readonly Dictionary<(char, Brush, bool), FormattedText> characters = [];

    DrawingContext dc = null!;
    double pixels = 1;
    Size cell;
    TimeAxis axis = null!;
    bool measuredWithGpu;

    public TerminalView(Settings settings, History history)
    {
        this.settings = settings;
        this.history = history;
        typeface = new Typeface(new FontFamily(settings.Font + ", Consolas, Courier New"),
            FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
    }

    /// <summary>Whether the user is dragging the window to a new place.</summary>
    public bool Moving { get; set; }

    int GraphColumns => settings.GraphColumns;
    int Right => Left + GraphColumns; // first column after the content
    int Columns => Right + 2;

    bool ShowGraph => settings.CpuGraph || settings.MemoryGraph;
    bool Mirrored => settings.CpuGraph && settings.MemoryGraph;
    int GraphRows => Mirrored ? 8 : 5;

    bool ShowGpuBar => settings.GpuBar && history.HasGpu;
    bool ShowGpuGraph => settings.GpuGraph && history.HasGpu && EnginePairs.Any();

    /// <summary>The engines to draw, two by two: one grows up and one grows down.</summary>
    IEnumerable<string[]> EnginePairs => settings.GpuEngines.Chunk(2).Where(pair => pair.Any(name => name.Length > 0));

    int BarRows => (settings.CpuBar ? 1 : 0) + (settings.MemoryBar ? 1 : 0) + (ShowGpuBar ? 1 : 0);
    bool ShowNow => BarRows > 0 || !ShowGraph && !ShowGpuGraph;
    int NowRows => ShowNow ? BarRows + 2 : 0;
    int HistoryRows => ShowGraph ? GraphRows + 2 : 0;
    int GpuRows => ShowGpuGraph ? EnginePairs.Count() * PairRows + 2 : 0;

    /// <summary>Short text for the tray icon, such as "CPU 14% | Memory 61%".</summary>
    public string Summary =>
        history.Latest is { } latest ? $"CPU {latest.Cpu:0}% | Memory {latest.MemPercent:0}%"
            + (latest.Gpu is { } gpu ? $" | GPU {gpu.Used:0}%" : "") : "";

    /// <summary>Draws again, also in another size if the GPU was found.</summary>
    public void Refresh()
    {
        if (measuredWithGpu != history.HasGpu)
            InvalidateMeasure();
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size available)
    {
        pixels = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        characters.Clear();
        measuredWithGpu = history.HasGpu;
        var sample = Format("0000000000", Theme.Text);
        cell = new Size(Snap(sample.Width / 10), Snap(sample.Height));
        // A narrow graph needs the room for older time
        axis = new TimeAxis(Dots, GraphColumns < Settings.MediumWidth ? 2 : 1, Range);
        return new Size(Columns * cell.Width + 2 * Padding, (NowRows + HistoryRows + GpuRows) * cell.Height + 2 * Padding);
    }

    protected override void OnRender(DrawingContext context)
    {
        dc = context;
        if (Moving || settings.Solid)
        {
            // Fully transparent pixels cannot be clicked, so moving needs a visible background
            dc.DrawRectangle(Theme.Solid(0x000000, settings.Solid ? 1 : 0.7),
                Moving ? new Pen(Theme.Warning, 2) : null, new Rect(RenderSize));
        }
        if (ShowNow && !settings.Solid)
            DrawBackground(Y(0), Y(NowRows - 0.5));
        if (ShowGraph && !settings.Solid)
            DrawBackground(Y(NowRows), Y(NowRows + HistoryRows - (ShowGpuGraph ? 0.5 : 0)));
        if (ShowGpuGraph && !settings.Solid)
            DrawBackground(Y(NowRows + HistoryRows), Y(NowRows + HistoryRows + GpuRows));

        var latest = history.Latest;
        var status = Moving ? new Title("drag to move", Theme.Warning)
            : new Title(latest == null ? "starting" : Describe(history.Busiest), Theme.Dim);

        if (ShowNow)
        {
            DrawBox(0, NowRows, Theme.NowBox, [new("Now", Theme.Title)], status);
            int row = 1;
            if (settings.CpuBar)
                DrawBar(row++, "C", history.Cpu, latest?.Cpu, 0, latest, "", Theme.Cpu);
            if (settings.MemoryBar)
                DrawBar(row++, "M", history.Memory, latest?.MemPercent, settings.ShowGpuShared ? latest?.GpuSharedPercent ?? 0 : 0,
                    latest, Gigabytes(latest), Theme.Memory);
            if (ShowGpuBar)
                DrawBar(row, "G", history.Gpu, latest?.Gpu?.Used, 0, latest, "", Theme.Gpu);
        }
        if (ShowGraph)
            DrawHistory(NowRows, latest, ShowNow ? null : status);
        if (ShowGpuGraph)
            DrawGpu(NowRows + HistoryRows, latest, ShowNow || ShowGraph ? null : status);
    }

    static string Describe(ProgramUse program)
    {
        string name = program.Name ?? "";
        if (name.Length > LongestName)
            name = name[..(LongestName - 1)] + "…";
        return $"{name} {program.Amount:0}%";
    }

    static string Gigabytes(Reading? reading) => reading == null ? ""
        : (reading.MemUsed / 1024.0).ToString(reading.MemUsed < 100 * 1024 ? "0.0" : "0", CultureInfo.InvariantCulture) + "G";

    void DrawBar(int row, string label, History.Series series, double? used, double gpuShared, Reading? latest, string detail, Gradient colors)
    {
        Text(2, row, label, Theme.Text);
        if (used == null || latest == null)
            return;

        int percentEnd = Right - 7;
        DrawMeter(row, percentEnd - 5 - Left, used.Value, gpuShared, history.Average(series, Hour, latest.T), colors);
        // An average, so that the color does not flash with every short peak
        double recent = history.Average(series, 10, latest.T);
        var level = recent >= 90 ? Theme.Critical : recent >= 75 ? Theme.Warning : Theme.Text;
        TextRight(percentEnd, row, $"{used:0}%", level);
        TextRight(Right, row, detail, Theme.Text);
    }

    /// <summary>
    /// How many of the filled dots, from the start, show shared GPU memory. At least one, because
    /// it is often less than a dot.
    /// </summary>
    static int GpuSharedDots(double percent, int all, int filled) =>
        percent <= 0 ? 0 : Math.Clamp((int)Math.Round(percent / 100 * all), 1, filled);

    /// <summary>Draws a row of dots that fills up with usage, with the average of the last hour in white.</summary>
    void DrawMeter(int row, int width, double used, double gpuShared, double average, Gradient colors)
    {
        var dots = new DotImage(width * cell.Width, cell.Height, this);
        int columns = dots.Width / DotPitch;
        int filled = (int)Math.Ceiling(Math.Clamp(used, 0, 100) / 100 * columns);
        int gpuDots = GpuSharedDots(gpuShared, columns, filled);
        int mark = Math.Clamp((int)(average / 100 * columns), 0, columns - 1);
        int top = (dots.Height - (MeterDots - 1) * DotPitch - DotSize) / 2;

        for (int column = 0; column < columns; column++)
        {
            if (Math.Abs(column - mark) == 1)
                continue; // a gap on each side makes the mark stand out
            var color = column == mark ? Theme.Mark
                : column < gpuDots ? Theme.GpuShared
                : column < filled ? colors.At((double)column / (columns - 1))
                : Theme.GridDots;
            for (int i = 0; i < MeterDots; i++)
                dots.Add(column * DotPitch, top + i * DotPitch, color);
        }
        dots.Draw(Left, row);
    }

    void DrawHistory(int top, Reading? latest, Title? status)
    {
        // A graph without its bar shows its value in the title
        var titles = new List<Title> { new("History", Theme.Title) };
        if (settings.CpuGraph && !settings.CpuBar && latest != null)
            titles.Add(new($"C {latest.Cpu:0}%", Theme.CpuTitle));
        if (settings.MemoryGraph && !settings.MemoryBar && latest != null)
            titles.Add(new($"M {latest.MemPercent:0}%", Theme.MemoryTitle));

        var ticks = DrawGraphBox(top, HistoryRows, Theme.HistoryBox, titles, status);
        var cpu = new Line("C", history.Cpu, Theme.Cpu);
        var memory = new Line("M", history.Memory, Theme.Memory, settings.ShowGpuShared ? history.GpuShared : null);
        DrawLines(top + 1, GraphRows, settings.CpuGraph ? cpu : memory, Mirrored ? memory : null, ticks, latest);
    }

    void DrawGpu(int top, Reading? latest, Title? status)
    {
        var titles = new List<Title> { new("GPU", Theme.Title) };
        if (!ShowGpuBar && latest?.Gpu is { } gpu)
            titles.Add(new($"G {gpu.Used:0}%", Theme.GpuTitle));

        var ticks = DrawGraphBox(top, GpuRows, Theme.GpuBox, titles, status);
        int row = top + 1;
        foreach (var pair in EnginePairs)
        {
            DrawLines(row, PairRows, new Line(Shorten(pair[0]), history.Engine(pair[0]), Theme.Gpu),
                new Line(Shorten(pair[1]), history.Engine(pair[1]), Theme.GpuDown), ticks, latest);
            row += PairRows;
        }
    }

    /// <summary>Up to three characters for a GPU engine, such as "VD1" for "Video Decode 1".</summary>
    static string Shorten(string engine)
    {
        var words = engine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string text = engine == "Copy" ? "CP" : words.Length == 1 ? words[0]
            : string.Concat(words.Select(w => char.IsDigit(w[0]) ? w : w[..1]));
        return text[..Math.Min(text.Length, words.Length == 1 ? 2 : 3)].ToUpperInvariant();
    }

    /// <summary>Draws the box of a graph with its times, and returns the ages to mark.</summary>
    List<int> DrawGraphBox(int top, int rows, Brush color, List<Title> titles, Title? status)
    {
        var labels = new List<(int Column, string Text)> { (Left, RangeLabel(settings.GraphHours)) };
        var ticks = new List<int>();
        foreach (var (age, label) in AllTicks.Where(t => t.Age < Range))
        {
            int start = (int)(Left + GraphColumns * (1 - (axis.ColumnAt(age) + 0.5) / Dots)) - label.Length / 2;
            int end = start + label.Length;
            if (end >= Right || labels.Any(l => start <= l.Column + l.Text.Length && end >= l.Column))
                continue;
            ticks.Add(age);
            labels.Add((start, label));
        }
        DrawBox(top, rows, color, titles, status, labels);
        return ticks;
    }

    /// <summary>A line of a graph. The part of it that is shared GPU memory gets its own color.</summary>
    sealed record Line(string Label, History.Series? Series, Gradient Colors, History.Series? GpuShared = null);

    /// <summary>
    /// Draws lines as dots, like braille characters. One grows up, and an optional second one
    /// grows down from the middle. Each column shows its highest second, so that short peaks
    /// stay visible however old they get.
    /// </summary>
    void DrawLines(int top, int rows, Line up, Line? down, IEnumerable<int> tickAges, Reading? latest)
    {
        void Label(int row, string text) => Text(text.Length > 1 ? 1 : 2, row, text, Theme.Text);
        int middle = top + rows / 2;
        int space = rows > PairRows ? 1 : 0; // between the labels and the middle
        Label(down == null ? middle : middle - 1 - space, up.Label);
        if (down != null)
            Label(middle + space, down.Label);

        long now = latest?.T ?? Recorder.CurrentTime();
        var dots = new DotImage(GraphColumns * cell.Width, rows * cell.Height, this);
        int columns = Dots;
        int baseline = down != null ? dots.Height / 2 : dots.Height;
        int levels = baseline / DotPitch;
        var blocks = axis.Blocks(now);

        void Dot(int column, int level, bool isDown, Color color) => dots.Add(
            dots.Width - (columns - column) * DotPitch,
            isDown ? baseline + (level + 1) * DotPitch - DotSize : baseline - level * DotPitch - DotSize,
            color);

        void Draw(Line line, bool isDown)
        {
            if (line.Series == null)
                return;
            var peaks = history.PeaksIn(blocks, line.Series, now);
            var gpuShared = line.GpuShared == null ? null : history.PeaksIn(blocks, line.GpuShared, now);
            for (int column = 0; column < columns; column++)
            {
                if (peaks[columns - 1 - column] is not { } peak)
                    continue;
                // One dot for zero, to tell it apart from no data
                int count = Math.Clamp((int)Math.Round(peak / 100 * levels), 1, levels);
                int gpuDots = GpuSharedDots(gpuShared?[columns - 1 - column] ?? 0, levels, count);
                for (int level = 0; level < count; level++)
                    Dot(column, level, isDown, level < gpuDots ? Theme.GpuShared
                        : peak < 0.5 ? Theme.Idle
                        : line.Colors.At((double)level / (levels - 1)));
            }
        }

        foreach (int age in tickAges)
        {
            int column = columns - 1 - axis.ColumnAt(age);
            for (int level = 0; level < levels; level++)
            {
                Dot(column, level, false, Theme.GridDots);
                if (down != null)
                    Dot(column, level, true, Theme.GridDots);
            }
        }
        Draw(up, false);
        if (down != null)
            Draw(down, true);
        dots.Draw(Left, top);
    }

    // Dots are spaced like the 2 by 4 dots of a braille character, in whole pixels
    int DotPitch => Math.Max(3, (int)Math.Round(Math.Min(cell.Width / 2, cell.Height / 4) * pixels));
    int DotSize => (DotPitch + 1) / 2;

    /// <summary>A transparent image to put dots on, measured in pixels.</summary>
    sealed class DotImage(double width, double height, TerminalView view)
    {
        public int Width { get; } = (int)Math.Round(width * view.pixels);
        public int Height { get; } = (int)Math.Round(height * view.pixels);

        readonly int[] image = new int[(int)Math.Round(width * view.pixels) * (int)Math.Round(height * view.pixels)];

        public void Add(int x, int y, Color color)
        {
            int argb = 255 << 24 | color.R << 16 | color.G << 8 | color.B;
            for (int i = 0; i < view.DotSize; i++)
                Array.Fill(image, argb, (y + i) * Width + x, view.DotSize);
        }

        public void Draw(int column, int row)
        {
            double dpi = 96 * view.pixels;
            var bitmap = BitmapSource.Create(Width, Height, dpi, dpi, PixelFormats.Pbgra32, null, image, Width * 4);
            view.dc.DrawImage(bitmap, new Rect(view.X(column), view.Y(row), Width / view.pixels, Height / view.pixels));
        }
    }

    /// <summary>Text set into the top border of a box.</summary>
    readonly record struct Title(string Text, Brush Brush)
    {
        public int Length => Text.Length;
    }

    /// <summary>
    /// Fills a box from border to border. It reaches past the top and bottom borders where
    /// text sits on them, which leaves a gap between the boxes.
    /// </summary>
    void DrawBackground(double top, double bottom) =>
        dc.DrawRoundedRectangle(Theme.Solid(0x000000, settings.Background), null,
            new Rect(new Point(X(0.5), top), new Point(X(Columns - 0.5) + LineWidth, bottom + LineWidth)),
            cell.Width / 2, cell.Width / 2);

    /// <summary>
    /// Draws a rounded box with titles in its top border, and labels in its bottom border
    /// given as column and text.
    /// </summary>
    void DrawBox(int top, int rows, Brush color, IEnumerable<Title> titles, Title? rightTitle,
        IEnumerable<(int Column, string Text)>? labels = null)
    {
        double line = LineWidth;
        double left = X(0.5), right = X(Columns - 0.5), upper = Y(top + 0.5), lower = Y(top + rows - 0.5);
        double radius = Snap(cell.Width / 2);

        void Horizontal(double from, double to, double y)
        {
            if (to > from)
                dc.DrawRectangle(color, null, new Rect(from, y, to - from, line));
        }
        void Vertical(double x, double from, double to) => dc.DrawRectangle(color, null, new Rect(x, from, line, to - from));

        Vertical(left, upper + radius, lower - radius + line);
        Vertical(right, upper + radius, lower - radius + line);
        var corners = new StreamGeometry();
        using (var path = corners.Open())
        {
            double half = line / 2;
            void Corner(double x, double y, int dx, int dy)
            {
                path.BeginFigure(new Point(x + half, y + half + dy * radius), false, false);
                path.ArcTo(new Point(x + half + dx * radius, y + half), new Size(radius, radius), 0, false,
                    dx == dy ? SweepDirection.Clockwise : SweepDirection.Counterclockwise, true, false);
            }
            Corner(left, upper, 1, 1);
            Corner(right, upper, -1, 1);
            Corner(left, lower, 1, -1);
            Corner(right, lower, -1, -1);
        }
        dc.DrawGeometry(null, new Pen(color, line), corners);

        // Top border: line, then small corners down around each title
        double x = left + radius;
        void DrawTitle(int column, Title title)
        {
            double start = X(column + 0.5), end = X(column + title.Length + 1.5);
            Horizontal(x, start + line, upper);
            Vertical(start, upper, Y(top + 1));
            Vertical(end, upper, Y(top + 1));
            Text(column + 1, top, title.Text, title.Brush, title.Brush == Theme.Title);
            x = end;
        }
        int column = 2;
        int limit = Columns - 3 - (rightTitle is { } r ? r.Length + 2 : 0);
        foreach (var title in titles.Where(t => column + t.Length + 2 <= limit))
        {
            DrawTitle(column, title);
            column += title.Length + 3;
        }
        if (rightTitle is { } last)
            DrawTitle(Columns - 4 - last.Length, last);
        Horizontal(x, right - radius + line, upper);

        x = left + radius;
        foreach (var (at, text) in (labels ?? []).OrderBy(l => l.Column))
        {
            Horizontal(x, X(at - 0.4), lower);
            Text(at, top + rows - 1, text, Theme.Dim);
            x = X(at + text.Length + 0.4);
        }
        Horizontal(x, right - radius + line, lower);
    }

    long Range => (long)settings.GraphHours * Hour;

    /// <summary>Width of the graph in dots.</summary>
    int Dots => (int)Math.Round(GraphColumns * cell.Width * pixels) / DotPitch;

    static string RangeLabel(int hours) =>
        hours <= 24 ? $"{hours}h" : hours % (7 * 24) == 0 ? $"{hours / (7 * 24)}w" : $"{hours / 24}d";

    /// <summary>Draws text with one character per cell, like a terminal.</summary>
    void Text(int column, int row, string text, Brush brush, bool bold = false)
    {
        for (int i = 0; i < text.Length; i++)
        {
            var shadow = Character(text[i], Theme.Shadow, bold);
            var position = new Point(X(column + i), Y(row));
            foreach (var (dx, dy) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1) })
                dc.DrawText(shadow, position + new Vector(dx / pixels, dy / pixels));
            dc.DrawText(Character(text[i], brush, bold), position);
        }
    }

    /// <summary>Keeps formatted characters, because the same ones are drawn again every second.</summary>
    FormattedText Character(char character, Brush brush, bool bold)
    {
        if (!characters.TryGetValue((character, brush, bold), out var formatted))
            characters[(character, brush, bold)] = formatted = Format(character.ToString(), brush, bold);
        return formatted;
    }

    void TextRight(int endColumn, int row, string text, Brush brush) =>
        Text(endColumn - text.Length, row, text, brush);

    double LineWidth => Math.Max(1, Math.Round(pixels)) / pixels;

    // Positions of cells, aligned to whole pixels
    double X(double column) => Snap(Padding + column * cell.Width);
    double Y(double row) => Snap(Padding + row * cell.Height);
    double Snap(double value) => Math.Round(value * pixels) / pixels;

    FormattedText Format(string text, Brush brush, bool bold = false)
    {
        var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            typeface, settings.FontSize, brush, pixels);
        if (bold)
            formatted.SetFontWeight(FontWeights.Bold);
        return formatted;
    }
}
