using System.Runtime.InteropServices;
using System.Text;
using Drawing = System.Drawing;

namespace HardwareStatsViewer;

/// <summary>Windows functions that WPF does not provide.</summary>
static class Native
{
    public const int ExtendedStyle = -20;
    public const long Transparent = 0x20, ToolWindow = 0x80, NoActivate = 0x08000000;
    public const uint ModAlt = 1, ModControl = 2, ModNoRepeat = 0x4000;
    public const int WmHotkey = 0x0312, WmEnterSizeMove = 0x0231, WmMoving = 0x0216;

    const int Style = -16;
    const long Caption = 0x00C00000;
    const uint NoSize = 1, NoMove = 2, NoZOrder = 4, NoActivateMove = 0x10;
    const nint TopMost = -1;
    const uint PreviousWindow = 3;
    const uint ForegroundChanged = 3, OrderChanged = 0x8004;
    const uint NearestMonitor = 2;

    // The desktop and the task switcher cover the screen but are not full-screen apps
    static readonly string[] Taskbars = ["Shell_TrayWnd", "Shell_SecondaryTrayWnd"];
    static readonly string[] ShellWindows = ["Progman", "WorkerW", "XamlExplorerHostIslandWindow"];

    public static Drawing.Rectangle GetBounds(nint window)
    {
        GetWindowRect(window, out var r);
        return Drawing.Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
    }

    /// <summary>Changes where Windows is about to move a window, given the data of a WM_MOVING message.</summary>
    public static void SetMovingBounds(nint data, Drawing.Rectangle bounds) =>
        Marshal.StructureToPtr(new NativeRect
        {
            Left = bounds.Left, Top = bounds.Top, Right = bounds.Right, Bottom = bounds.Bottom,
        }, data, false);

    public static void MoveTo(nint window, int x, int y) =>
        SetWindowPos(window, 0, x, y, 0, 0, NoSize | NoZOrder | NoActivateMove);

    /// <summary>Whether the active window covers the whole monitor that <paramref name="window"/> is on.</summary>
    public static bool IsFullScreenAppOn(nint window)
    {
        nint active = GetForegroundWindow();
        if (active == 0 || active == window)
            return false;

        nint monitor = MonitorFromWindow(window, NearestMonitor);
        if (MonitorFromWindow(active, NearestMonitor) != monitor)
            return false;

        // A maximized window can also cover the monitor, but it keeps its title bar style
        if ((GetWindowLongPtr(active, Style) & Caption) == Caption)
            return false;

        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info) || !GetWindowRect(active, out var r))
            return false;
        var screen = info.Monitor;
        if (r.Left > screen.Left || r.Top > screen.Top || r.Right < screen.Right || r.Bottom < screen.Bottom)
            return false;

        return !ShellWindows.Contains(ClassName(active));
    }

    /// <summary>
    /// Moves a window back above the taskbar, which comes to the front when it is clicked.
    /// Does nothing if it is above already, so that open menus are not covered.
    /// </summary>
    public static void KeepAboveTaskbar(nint window)
    {
        for (nint above = GetWindow(window, PreviousWindow); above != 0; above = GetWindow(above, PreviousWindow))
        {
            if (!Taskbars.Contains(ClassName(above)))
                continue;
            SetWindowPos(window, TopMost, 0, 0, 0, 0, NoSize | NoMove | NoActivateMove);
            return;
        }
    }

    /// <summary>
    /// Calls back on this thread when another window becomes active, or when windows move in
    /// front of each other. The taskbar comes to the front only after it becomes active.
    /// </summary>
    public static void WatchWindows(Action changed)
    {
        windowEvent = (_, type, window, _, _, _, _) =>
        {
            if (type == ForegroundChanged || window == GetDesktopWindow())
                changed();
        };
        SetWinEventHook(ForegroundChanged, ForegroundChanged, 0, windowEvent, 0, 0, 0);
        SetWinEventHook(OrderChanged, OrderChanged, 0, windowEvent, 0, 0, 0);
    }

    static WindowEvent? windowEvent; // Windows does not keep the callback alive

    delegate void WindowEvent(nint hook, uint type, nint window, int item, int child, uint thread, uint time);

    static string ClassName(nint window)
    {
        var name = new StringBuilder(64);
        GetClassName(window, name, name.Capacity);
        return name.ToString();
    }

    [StructLayout(LayoutKind.Sequential)]
    struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo { public int Size; public NativeRect Monitor, Work; public uint Flags; }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    public static extern nint GetWindowLongPtr(nint window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    public static extern nint SetWindowLongPtr(nint window, int index, nint value);

    [DllImport("user32.dll")]
    public static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    static extern bool GetWindowRect(nint window, out NativeRect rect);

    [DllImport("user32.dll")]
    static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    static extern nint GetDesktopWindow();

    [DllImport("user32.dll")]
    static extern nint GetWindow(nint window, uint relation);

    [DllImport("user32.dll")]
    static extern nint SetWinEventHook(uint first, uint last, nint module, WindowEvent callback, uint process, uint thread, uint flags);

    [DllImport("user32.dll")]
    static extern nint MonitorFromWindow(nint window, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)]
    static extern int GetClassName(nint window, StringBuilder name, int length);
}
