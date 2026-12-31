using System.IO;
using System.Windows;

namespace HardwareStatsViewer;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        // Another data folder can be given to try things out
        string? other = args.FirstOrDefault();
        using var single = new Mutex(true, other == null ? "HardwareStatsViewer" : "HardwareStatsViewer test", out bool first);
        if (!first)
            return;

        string folder = other ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".hardware-stats-viewer");
        var settings = Settings.Load(Path.Combine(folder, "settings.json"));
        var log = new Log(Path.Combine(folder, "log"));
        var history = new History();
        using var recorder = new Recorder(log, history);

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.SessionEnding += (_, _) => recorder.Dispose(); // Windows may not wait for a normal exit
        var overlay = new Overlay(settings, recorder, history);
        overlay.Show();
        using var tray = new Tray(overlay, settings, log, history);
        app.Run();
    }
}
