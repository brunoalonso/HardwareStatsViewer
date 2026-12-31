using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace HardwareStatsViewer;

/// <summary>The transparent, click-through window that stays on top of everything.</summary>
sealed class Overlay : Window
{
    const double SnapDistance = 20;

    readonly Settings settings;
    readonly Recorder recorder;
    readonly TerminalView view;
    nint handle;
    bool hiddenByUser;
    bool dragging;
    Drawing.Size grab; // from the window's corner to the mouse while dragging

    public Overlay(Settings settings, Recorder recorder, History history)
    {
        this.settings = settings;
        this.recorder = recorder;
        view = new TerminalView(settings, history);

        Title = "Hardware Stats Viewer";
        Content = view;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;

        SourceInitialized += (_, _) => Initialize();
        Closed += (_, _) => handle = 0; // stops updates that still arrive during exit
        SizeChanged += (_, _) => PlaceLater();
        DpiChanged += (_, _) =>
        {
            Refresh();
            PlaceLater();
        };
        SystemEvents.DisplaySettingsChanged += (_, _) => PlaceLater();
        MouseLeftButtonDown += (_, _) => Drag();

        Native.WatchWindows(UpdateVisibility);

        recorder.Changed += () => Dispatcher.BeginInvoke(Update);
        Refresh();
    }

    /// <summary>Whether Ctrl+Alt+T is ours; another program may already use it.</summary>
    public bool HasHotkey { get; private set; }

    public bool Moving => view.Moving;

    public string Summary => view.Summary;

    /// <summary>Redraws with the current readings and settings.</summary>
    public void Refresh()
    {
        recorder.Load(settings.GraphHours);
        Opacity = Moving || settings.Solid ? 1 : settings.Opacity;
        view.InvalidateMeasure();
        view.InvalidateVisual();
        UpdateVisibility();
    }

    /// <summary>Draws a new reading. While hidden, readings are only recorded.</summary>
    void Update()
    {
        UpdateVisibility();
        if (IsVisible)
            view.Refresh();
    }

    public void ToggleVisible()
    {
        hiddenByUser = !hiddenByUser;
        SetMoving(false);
    }

    /// <summary>Starts or cancels moving. While moving, the window accepts the mouse.</summary>
    public void SetMoving(bool moving)
    {
        if (moving)
            hiddenByUser = false;
        view.Moving = moving;
        SetClickThrough(!moving);
        Refresh();
    }

    void Initialize()
    {
        handle = new WindowInteropHelper(this).Handle;
        SetClickThrough(true);
        HasHotkey = Native.RegisterHotKey(handle, 1, Native.ModControl | Native.ModAlt | Native.ModNoRepeat, 'T');
        HwndSource.FromHwnd(handle).AddHook(HandleMessage);
    }

    nint HandleMessage(nint _, int message, nint wParam, nint lParam, ref bool handled)
    {
        switch (message)
        {
            case Native.WmHotkey:
                ToggleVisible();
                handled = true;
                break;

            case Native.WmEnterSizeMove:
                grab = new Drawing.Size(Forms.Cursor.Position - (Drawing.Size)Native.GetBounds(handle).Location);
                break;

            case Native.WmMoving when settings.SnapToEdges:
                // Start from the mouse, not from the last position, or the window would stick to the edge
                var bounds = new Drawing.Rectangle(Forms.Cursor.Position - grab, Native.GetBounds(handle).Size);
                int distance = (int)(SnapDistance * VisualTreeHelper.GetDpi(this).DpiScaleX);
                Native.SetMovingBounds(lParam, Snap(bounds, Forms.Screen.FromRectangle(bounds).WorkingArea, distance));
                handled = true;
                return 1;
        }
        return 0;
    }

    /// <summary>Lines the window up with any edge of the area that is close enough.</summary>
    static Drawing.Rectangle Snap(Drawing.Rectangle bounds, Drawing.Rectangle area, int distance)
    {
        if (Math.Abs(bounds.Left - area.Left) <= distance)
            bounds.X = area.Left;
        else if (Math.Abs(bounds.Right - area.Right) <= distance)
            bounds.X = area.Right - bounds.Width;

        if (Math.Abs(bounds.Top - area.Top) <= distance)
            bounds.Y = area.Top;
        else if (Math.Abs(bounds.Bottom - area.Bottom) <= distance)
            bounds.Y = area.Bottom - bounds.Height;
        return bounds;
    }

    void SetClickThrough(bool enabled)
    {
        long style = Native.GetWindowLongPtr(handle, Native.ExtendedStyle);
        style |= Native.ToolWindow | Native.NoActivate;
        style = enabled ? style | Native.Transparent : style & ~Native.Transparent;
        Native.SetWindowLongPtr(handle, Native.ExtendedStyle, (nint)style);
    }

    void UpdateVisibility()
    {
        if (handle == 0)
            return;
        bool covered = settings.HideOnFullScreen && !Moving && Native.IsFullScreenAppOn(handle);
        if (hiddenByUser || covered)
        {
            Hide();
            return;
        }
        if (!IsVisible)
        {
            Show();
            view.InvalidateVisual();
        }
        Native.KeepAboveTaskbar(handle);
    }

    void Drag()
    {
        if (!Moving)
            return;
        dragging = true;
        DragMove(); // returns when the mouse button is released
        dragging = false;

        var bounds = Native.GetBounds(handle);
        var screen = Forms.Screen.FromRectangle(bounds).WorkingArea;
        bool right = bounds.Left + bounds.Width / 2 > screen.Left + screen.Width / 2;
        bool bottom = bounds.Top + bounds.Height / 2 > screen.Top + screen.Height / 2;
        settings.Position = new Anchor(
            right ? bounds.Right : bounds.Left, bottom ? bounds.Bottom : bounds.Top, right, bottom);
        settings.Save();
        SetMoving(false);
    }

    void PlaceLater() => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Place);

    void Place()
    {
        if (handle == 0 || dragging)
            return;

        var bounds = Native.GetBounds(handle);
        if (settings.Position is { } position)
        {
            bounds.X = position.Right ? position.X - bounds.Width : position.X;
            bounds.Y = position.Bottom ? position.Y - bounds.Height : position.Y;
        }

        // Also covers a saved position on a monitor that is not connected now
        bool onScreen = Forms.Screen.AllScreens.Any(s => s.Bounds.Contains(
            bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2));
        if (settings.Position == null || !onScreen)
        {
            var screen = Forms.Screen.PrimaryScreen!.WorkingArea;
            bounds.X = screen.Right - bounds.Width;
            bounds.Y = screen.Top;
        }
        Native.MoveTo(handle, bounds.X, bounds.Y);
    }
}
