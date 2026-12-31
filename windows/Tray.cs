using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

namespace HardwareStatsViewer;

/// <summary>The tray icon and its menu, the only way to control a click-through window.</summary>
sealed class Tray : IDisposable
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunName = "HardwareStatsViewer";

    readonly Overlay overlay;
    readonly Settings settings;
    readonly Log log;
    readonly History history;
    readonly ToolStripMenuItem engines = new("GPU engines");
    string[] listedEngines = [];
    readonly NotifyIcon icon;

    public Tray(Overlay overlay, Settings settings, Log log, History history)
    {
        this.overlay = overlay;
        this.settings = settings;
        this.log = log;
        this.history = history;

        var opacity = Choices("Opacity", [("100%", 1), ("80%", 0.8), ("60%", 0.6), ("40%", 0.4)],
            () => settings.Opacity, value => settings.Opacity = value);
        var background = Choices("Background", [("0%", 0), ("20%", 0.2), ("35%", 0.35), ("60%", 0.6), ("85%", 0.85)],
            () => settings.Background, value => settings.Background = value);

        var gpuBar = Toggle("GPU bar", () => settings.GpuBar, on => settings.GpuBar = on);
        var gpuGraph = Toggle("GPU graph", () => settings.GpuGraph, on => settings.GpuGraph = on);
        var menu = new ContextMenuStrip();
        var logFolder = new ToolStripMenuItem("", null, (_, _) => OpenLogFolder());
        menu.Opening += (_, _) =>
        {
            opacity.Enabled = background.Enabled = !settings.Solid;
            gpuBar.Visible = gpuGraph.Visible = engines.Visible = history.HasGpu;
            ListEngines();
            logFolder.Text = $"Open log folder ({FormatSize(log.Size)})";
        };
        menu.Items.AddRange([
            new ToolStripMenuItem("Show / hide", null, (_, _) => overlay.ToggleVisible())
            {
                ShortcutKeyDisplayString = overlay.HasHotkey ? "Ctrl+Alt+T" : "",
            },
            new ToolStripSeparator(),
            Toggle("CPU bar", () => settings.CpuBar, on => settings.CpuBar = on),
            Toggle("Memory bar", () => settings.MemoryBar, on => settings.MemoryBar = on),
            gpuBar,
            Toggle("CPU graph", () => settings.CpuGraph, on => settings.CpuGraph = on),
            Toggle("Memory graph", () => settings.MemoryGraph, on => settings.MemoryGraph = on),
            gpuGraph,
            engines,
            Toggle("Show GPU shared memory", () => settings.ShowGpuShared, on => settings.ShowGpuShared = on),
            Choices("Graph range",
                [("1 hour", 1), ("6 hours", 6), ("24 hours", 24), ("1 week", 7 * 24), ("2 weeks", 14 * 24), ("5 weeks", 35 * 24)],
                () => settings.GraphHours, value => settings.GraphHours = (int)value),
            Choices("Width", [("Narrow", Settings.NarrowWidth), ("Medium", Settings.MediumWidth), ("Wide", 88), ("Extra wide", 120)],
                () => settings.GraphColumns, value => settings.GraphColumns = (int)value),
            new ToolStripSeparator(),
            Item("Move", () => overlay.Moving, () => overlay.SetMoving(!overlay.Moving)),
            Toggle("Snap to edges", () => settings.SnapToEdges, on => settings.SnapToEdges = on),
            Toggle("No transparency", () => settings.Solid, on => settings.Solid = on),
            opacity,
            background,
            Toggle("Hide during full-screen apps", () => settings.HideOnFullScreen, on => settings.HideOnFullScreen = on),
            Item("Start with Windows", StartsWithWindows, () => StartWithWindows(!StartsWithWindows())),
            new ToolStripSeparator(),
            logFolder,
            new ToolStripMenuItem("Exit", null, (_, _) => System.Windows.Application.Current.Shutdown()),
        ]);

        icon = new NotifyIcon { Icon = DrawIcon(), ContextMenuStrip = menu, Visible = true };
        icon.MouseMove += (_, _) => UpdateTooltip();
        UpdateTooltip();
    }

    public void Dispose() => icon.Dispose();

    void UpdateTooltip() => icon.Text = overlay.Summary is { Length: > 0 } text ? text : "Hardware Stats Viewer: starting";

    ToolStripMenuItem Toggle(string text, Func<bool> get, Action<bool> set) =>
        Item(text, get, () => Apply(() => set(!get())));

    ToolStripMenuItem Choices(string text, (string Label, double Value)[] options, Func<double> get, Action<double> set)
    {
        var menu = new ToolStripMenuItem(text);
        foreach (var (label, value) in options)
            menu.DropDownItems.Add(Item(label, () => Math.Abs(get() - value) < 0.001, () => Apply(() => set(value))));
        return menu;
    }

    /// <summary>A menu item whose check mark is read again each time the menu is drawn.</summary>
    static ToolStripMenuItem Item(string text, Func<bool> isChecked, Action click)
    {
        var item = new ToolStripMenuItem(text, null, (_, _) => click());
        item.OwnerChanged += (_, _) =>
        {
            if (item.Owner is ToolStripDropDown owner)
                owner.Opening += (_, _) => item.Checked = isChecked();
        };
        return item;
    }

    void Apply(Action change)
    {
        change();
        settings.Save();
        overlay.Refresh();
    }

    /// <summary>Fills the menu with the engines that this PC has, for each place in the graph.</summary>
    void ListEngines()
    {
        var names = history.Latest?.Gpu?.Engines.Select(e => e.Name).ToArray() ?? listedEngines;
        if (engines.DropDownItems.Count == 0 || !names.SequenceEqual(listedEngines))
        {
            listedEngines = names;
            foreach (var old in engines.DropDownItems.Cast<ToolStripItem>().ToArray())
                old.Dispose();
            for (int i = 0; i < settings.GpuEngines.Length; i++)
            {
                int place = i;
                var menu = new ToolStripMenuItem();
                foreach (string name in names.Prepend(""))
                    menu.DropDownItems.Add(Item(name.Length == 0 ? "None" : name, () => settings.GpuEngines[place] == name,
                        () => Apply(() => settings.GpuEngines[place] = name)));
                engines.DropDownItems.Add(menu);
            }
        }
        for (int i = 0; i < settings.GpuEngines.Length; i++)
            engines.DropDownItems[i].Text = $"Line {i + 1}: {(settings.GpuEngines[i] is { Length: > 0 } name ? name : "None")}";
    }

    void OpenLogFolder()
    {
        Directory.CreateDirectory(log.Folder);
        Process.Start(new ProcessStartInfo(log.Folder) { UseShellExecute = true })?.Dispose();
    }

    static string FormatSize(long bytes) => bytes switch
    {
        < 1024 * 1024 => $"{(bytes + 1023) / 1024} KB",
        < 1024 * 1024 * 1024 => $"{bytes / (1024 * 1024)} MB",
        _ => $"{bytes / (1024.0 * 1024 * 1024):0.0} GB",
    };

    static bool StartsWithWindows()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(RunName) as string == $"\"{Environment.ProcessPath}\"";
    }

    static void StartWithWindows(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled)
            key.SetValue(RunName, $"\"{Environment.ProcessPath}\"");
        else
            key.DeleteValue(RunName, throwOnMissingValue: false);
    }

    static Icon DrawIcon()
    {
        using var bitmap = new Bitmap(32, 32);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(Color.FromArgb(12, 14, 18));
            using var cpu = new SolidBrush(Color.FromArgb(127, 216, 143));
            using var memory = new SolidBrush(Color.FromArgb(79, 195, 247));
            foreach (var (x, up, down) in new[] { (4, 5, 6), (10, 11, 8), (16, 7, 9), (22, 12, 9) })
            {
                graphics.FillRectangle(cpu, x, 16 - up, 5, up);
                graphics.FillRectangle(memory, x, 17, 5, down);
            }
        }
        return Icon.FromHandle(bitmap.GetHicon());
    }
}
