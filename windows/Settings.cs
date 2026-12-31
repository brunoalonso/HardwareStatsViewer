using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HardwareStatsViewer;

/// <summary>User preferences, saved in ~/.hardware-stats-viewer/settings.json.</summary>
sealed class Settings
{
    public const int NarrowWidth = 44, MediumWidth = 64;
    static readonly string[] DefaultGpuEngines = ["3D", "Copy", "Video Decode", "Video Processing"];

    static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
    };

    string path = "";

    public bool CpuBar { get; set; } = true;
    public bool MemoryBar { get; set; } = true;
    public bool CpuGraph { get; set; } = true;
    public bool MemoryGraph { get; set; } = true;

    // Not shown on a PC that does not report its GPU
    public bool GpuBar { get; set; } = true;
    public bool GpuGraph { get; set; } = true;

    /// <summary>The engines in the GPU graph from top to bottom, or empty for none.</summary>
    public string[] GpuEngines { get; set; } = DefaultGpuEngines;

    /// <summary>Paints the part of the memory that the GPU uses in another color.</summary>
    public bool ShowGpuShared { get; set; }

    public int GraphHours { get; set; } = 24;

    /// <summary>Width of the graph in characters; the rest of the window follows it.</summary>
    public int GraphColumns { get; set; } = NarrowWidth;

    public string Font { get; set; } = "Cascadia Mono";
    public double FontSize { get; set; } = 12;
    public double Opacity { get; set; } = 1;
    public double Background { get; set; } = 0.35;

    /// <summary>No transparency at all; Opacity and Background are ignored.</summary>
    public bool Solid { get; set; }

    public bool HideOnFullScreen { get; set; } = true;
    public bool SnapToEdges { get; set; } = true;

    /// <summary>Position in screen pixels, or null for the default corner.</summary>
    public Anchor? Position { get; set; }

    public static Settings Load(string path)
    {
        Settings? settings = null;
        try
        {
            settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(path), Options);
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            // Missing or broken file: use the defaults
        }

        settings ??= new Settings();
        settings.path = path;
        if (settings.GpuEngines is not { Length: 4 } || settings.GpuEngines.Contains(null))
            settings.GpuEngines = DefaultGpuEngines;
        settings.GpuEngines = [.. settings.GpuEngines]; // the menu changes it, but not the defaults
        settings.GraphHours = Math.Clamp(settings.GraphHours, 1, History.MaxDays * 24);
        settings.GraphColumns = Math.Clamp(settings.GraphColumns, 30, 200);
        settings.FontSize = Math.Clamp(settings.FontSize, 6, 48);
        settings.Opacity = Math.Clamp(settings.Opacity, 0.1, 1);
        settings.Background = Math.Clamp(settings.Background, 0, 1);
        return settings;
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, Options));
    }
}

/// <summary>
/// The window corner nearest to a screen corner. It stays in place when the size changes,
/// so the window grows away from the screen edges.
/// </summary>
sealed record Anchor(int X, int Y, bool Right, bool Bottom);
