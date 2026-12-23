using System.IO;
using System.Text.Json;

namespace Volt.Desktop.Services;

public enum ThemeChoice { System = 0, Light = 1, Dark = 2 }

public sealed class AppSettings
{
    public string Language { get; set; } = "";
    public ThemeChoice Theme { get; set; } = ThemeChoice.System;
    public int PeriodMs { get; set; } = 1000;
    /// <summary>Empty = default location (%LOCALAPPDATA%\Volt, or .\data in portable mode).</summary>
    public string DataDirectory { get; set; } = "";
    public List<string> Favorites { get; set; } = [];
    public List<string> ChartedMetrics { get; set; } = [];
    public bool MarkerHotkey { get; set; } = true;
    /// <summary>Keep thread switches of the last seconds in memory to explain a freeze. Off by default: it costs memory and a little speed.</summary>
    public bool BlackBox { get; set; }
    /// <summary>Catch stutters while a game is recorded and name their cause afterwards.</summary>
    public bool BlackBoxInGames { get; set; } = true;
    public string BenchDiskDirectory { get; set; } = "";

    /// <summary>Keep the last minutes in a rolling recording, so the time before a crash or a stutter is never lost.</summary>
    public bool BackgroundRecording { get; set; } = true;
    public int BackgroundMinutes { get; set; } = 30;
    /// <summary>Start a recording automatically when a game from a game library folder starts.</summary>
    public bool AutoRecordGames { get; set; } = true;
    /// <summary>Installations from before 0.31 had automatic recording off; it is switched on once and then left to the user.</summary>
    public bool AutoRecordIntroduced { get; set; }
    public List<string> ExtraGames { get; set; } = [];
    public bool TrayIcon { get; set; } = true;
    public bool CloseToTray { get; set; }
    /// <summary>The question what closing the window should do has been answered.</summary>
    public bool CloseAsked { get; set; }
    public bool Alerts { get; set; } = true;
    public double AlertCpuTemperature { get; set; } = 95;
    public double AlertGpuTemperature { get; set; } = 100;
    public bool AlertHardwareErrors { get; set; } = true;
    /// <summary>Capture frame times with PresentMon while recording.</summary>
    public bool CaptureFrames { get; set; } = true;
    public bool OverlayEnabled { get; set; } = true;
    /// <summary>0 = top left, 1 = top right, 2 = bottom left, 3 = bottom right.</summary>
    public int OverlayCorner { get; set; }
    public double OverlayScale { get; set; } = 1.0;
    public double OverlayOpacity { get; set; } = 0.67;
    /// <summary>What the overlay shows (see OverlayLayout); null = the standard set.</summary>
    public List<string>? OverlayItems { get; set; }
    /// <summary>Order of the overlay's lines; null = the standard order.</summary>
    public List<string>? OverlayOrder { get; set; }
    /// <summary>Everything in one line instead of lines below each other.</summary>
    public bool OverlayOneLine { get; set; }
    public bool OverlayColors { get; set; } = true;
    /// <summary>Before 0.31 the graph was the only thing that could be hidden; taken over once.</summary>
    public bool OverlayGraph { get; set; } = true;
    /// <summary>Show the overlay while a detected game runs (needs automatic game detection).</summary>
    public bool OverlayOnGame { get; set; }
    /// <summary>Look for a new version once a day. Null = the user has not been asked yet.</summary>
    public bool? CheckUpdates { get; set; }
    public DateTime LastUpdateCheckUtc { get; set; }
    /// <summary>Shows functions that have not been tried on enough real hardware yet (automatic graphics card tuning).</summary>
    public bool Experimental { get; set; }
    /// <summary>Delete recordings older than this many days at start; 0 = keep forever.</summary>
    public int KeepSessionsDays { get; set; }
    /// <summary>Start with administrator rights (all sensors, optimisation, self-tests); default on.</summary>
    public bool AlwaysAdmin { get; set; } = true;
    /// <summary>Per-game overrides, keyed by executable name (case-insensitive).</summary>
    public Dictionary<string, GameProfile> GameProfiles
    {
        get => _gameProfiles;
        // JSON creates an ordinal dictionary; executable names must match regardless of case.
        set => _gameProfiles = new Dictionary<string, GameProfile>(value ?? [], StringComparer.OrdinalIgnoreCase);
    }
    private Dictionary<string, GameProfile> _gameProfiles = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Effective rule: the game's own choice if set, otherwise the global switch.</summary>
    public bool ShouldRecord(string game) => GameProfiles.TryGetValue(game, out var p) && p.Record is { } r ? r : AutoRecordGames;
    public bool ShouldShowOverlay(string game) => GameProfiles.TryGetValue(game, out var p) && p.Overlay is { } o ? o : OverlayOnGame;
    /// <summary>User-defined alerts on any sensor.</summary>
    public List<CustomAlert> CustomAlerts { get; set; } = [];
    /// <summary>Host for the optional ping measurement; empty = off (Volt then sends nothing over the network).</summary>
    public string PingHost { get; set; } = "";

    /// <summary>Folders the disk space helper moved to another drive (a junction stays at the old place).</summary>
    public List<MovedFolder> MovedFolders { get; set; } = [];
    /// <summary>Steps of the blue screen plan the user marked as done, with the time (UTC).</summary>
    public Dictionary<string, DateTime> CrashSteps { get; set; } = [];

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static string DefaultDirectory
    {
        get
        {
            // Portable mode: a file named "portable" next to Volt.exe keeps all data beside the program.
            string exeDir = AppContext.BaseDirectory;
            if (File.Exists(Path.Combine(exeDir, "portable")) || File.Exists(Path.Combine(exeDir, "portable.txt")))
                return Path.Combine(exeDir, "data");
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Volt");
        }
    }

    public static string SettingsPath => Path.Combine(DefaultDirectory, "settings.json");

    public string EffectiveDataDirectory => string.IsNullOrWhiteSpace(DataDirectory) ? DefaultDirectory : DataDirectory;

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath), Options) ?? new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // A damaged settings file falls back to defaults instead of blocking the start.
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(DefaultDirectory);
            string temp = SettingsPath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, Options));
            File.Move(temp, SettingsPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Settings are a convenience; failing to save them must not break the app.
        }
    }
}

/// <summary>Alert when a metric stays above (or below) a value for the given number of seconds.</summary>
public sealed class CustomAlert
{
    public string MetricKey { get; set; } = "";
    public string Title { get; set; } = "";
    public bool Above { get; set; } = true;
    public double Threshold { get; set; }
    public int Seconds { get; set; } = 5;
}

public sealed class MovedFolder
{
    public string Source { get; set; } = "";
    public string Target { get; set; } = "";
}

/// <summary>Per-game choices; null means "use the global setting".</summary>
public sealed class GameProfile
{
    public bool? Record { get; set; }
    public bool? Overlay { get; set; }
    public string Note { get; set; } = "";
}
