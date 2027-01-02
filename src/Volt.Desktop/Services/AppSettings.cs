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
    /// <summary>Programs that are never taken for a game, by the name of the file or of their recordings.</summary>
    public List<string> NotGames { get; set; } = [];
    public bool TrayIcon { get; set; } = true;
    public bool CloseToTray { get; set; }
    /// <summary>The question what closing the window should do has been answered.</summary>
    public bool CloseAsked { get; set; }
    public bool Alerts { get; set; } = true;
    public double AlertCpuTemperature { get; set; } = 95;
    public double AlertGpuTemperature { get; set; } = 100;
    /// <summary>Warn at the limit of this very processor and card. Null = not chosen: yes, unless somebody has set a temperature of his own.</summary>
    public bool? AlertOwnLimits { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public bool UsesOwnLimits => AlertOwnLimits ?? AlertCpuTemperature == 95;
    /// <summary>When the user was last told that a part works at its own limit.</summary>
    public Dictionary<string, DateTime> LimitsTold { get; set; } = [];
    /// <summary>What the user does not want to be warned about, by the key of the warning.</summary>
    public Dictionary<string, SilencedAlert> SilencedAlerts { get; set; } = [];
    public bool AlertHardwareErrors { get; set; } = true;
    /// <summary>Capture frame times with PresentMon while recording.</summary>
    public bool CaptureFrames { get; set; } = true;
    public bool OverlayEnabled { get; set; } = true;
    /// <summary>0 = top left, 1 = top right, 2 = bottom left, 3 = bottom right.</summary>
    public int OverlayCorner { get; set; }
    public double OverlayScale { get; set; } = 1.0;
    /// <summary>Larger on monitors with more pixels. Null = not chosen: yes, unless somebody has set a size of his own for his monitor.</summary>
    public bool? OverlayAutoSize { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public bool OverlayGrows => OverlayAutoSize ?? OverlayScale == 1;
    public double OverlayOpacity { get; set; } = 0.67;
    /// <summary>The panel was open when Volt ended, where it was (pixels of the desktop: left, top, right, bottom) and whether it filled the monitor.</summary>
    public bool PanelOpen { get; set; }
    public string PanelPlace { get; set; } = "";
    public bool PanelFull { get; set; }
    /// <summary>The panel also comes back when Volt starts unseen in the tray, as with Windows: for a screen that shows nothing else.</summary>
    public bool PanelInTray { get; set; }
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
    /// <summary>Settings of the graphics card made through Volt; null when there are none.</summary>
    public Volt.Gpu.GpuTuned? GpuTuned { get; set; }
    /// <summary>Delete recordings older than this many days at start; 0 = keep forever.</summary>
    public int KeepSessionsDays { get; set; }
    /// <summary>Start with administrator rights (all sensors, optimisation, self-tests); default on.</summary>
    public bool AlwaysAdmin { get; set; } = true;
    /// <summary>
    /// The first start: nobody has been asked about administrator rights yet. The question of Windows before there is any window of
    /// Volt explains nothing, so Volt starts without and asks on its first page. Settings from before 1.0.0-beta.31 do not have it.
    /// </summary>
    public bool AskAdmin { get; set; }
    /// <summary>When Volt was started for the first time; null in settings from before 1.0.0-beta.41.</summary>
    public DateTime? FirstUsedUtc { get; set; }
    /// <summary>Whoever has just come with a problem is not asked about later versions.</summary>
    internal static bool KnowsVolt(DateTime? firstUsedUtc, DateTime nowUtc) => firstUsedUtc is not { } first || nowUtc - first > TimeSpan.FromHours(20) || first - nowUtc > TimeSpan.FromHours(20);
    /// <summary>Whether a start without the rights asks Windows for them.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool WantsAdmin => AlwaysAdmin && !AskAdmin;
    /// <summary>Per-game overrides, keyed by executable name (case-insensitive).</summary>
    public Dictionary<string, GameProfile> GameProfiles
    {
        get => _gameProfiles;
        // JSON creates an ordinal dictionary; executable names must match regardless of case.
        set => _gameProfiles = new Dictionary<string, GameProfile>(value ?? [], StringComparer.OrdinalIgnoreCase);
    }
    private Dictionary<string, GameProfile> _gameProfiles = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Effective rule: the game's own choice if set, otherwise the global switch.</summary>
    /// <param name="file">Name of the executable: rules made for "javaw" before 0.200 still count for Minecraft.</param>
    public bool ShouldRecord(string game, string file = "") => ProfileOf(game, file)?.Record ?? AutoRecordGames;
    public bool ShouldShowOverlay(string game, string file = "") => ProfileOf(game, file)?.Overlay ?? OverlayOnGame;

    /// <summary>The lists are replaced and not changed: the watcher reads them from another thread.</summary>
    /// <param name="file">Name of the executable.</param>
    /// <param name="game">Name of its recordings; the same for all but games inside of java or dotnet.</param>
    public void CallGame(string file, string game)
    {
        NotGames = Without(NotGames, file, game);
        ExtraGames = [.. Without(ExtraGames, file), file];
        // Whoever says so wants it recorded, also when the general switch is off.
        if (ShouldRecord(game, file)) return;
        if (!GameProfiles.TryGetValue(game, out var own)) GameProfiles[game] = own = new GameProfile();
        own.Record = true;
    }

    public void CallNoGame(string name)
    {
        ExtraGames = Without(ExtraGames, name);
        NotGames = [.. Without(NotGames, name), name];
    }

    private static List<string> Without(List<string> list, params string[] names) => list.Where(x => !names.Contains(x, StringComparer.OrdinalIgnoreCase)).ToList();

    private GameProfile? ProfileOf(string game, string file) => GameProfiles.TryGetValue(game, out var own) ? own : GameProfiles.GetValueOrDefault(file);
    /// <summary>User-defined alerts on any sensor.</summary>
    public List<CustomAlert> CustomAlerts { get; set; } = [];
    /// <summary>Host for the optional ping measurement; empty = off (Volt then sends nothing over the network).</summary>
    public string PingHost { get; set; } = "";

    /// <summary>Folders the disk space helper moved to another drive (a junction stays at the old place).</summary>
    public List<MovedFolder> MovedFolders { get; set; } = [];
    /// <summary>Said at a start that older moved folders may be open to others; once is enough, the page goes on showing it.</summary>
    public bool MovedAccessTold { get; set; }
    /// <summary>Steps of the blue screen plan the user marked as done, with the time (UTC).</summary>
    public Dictionary<string, DateTime> CrashSteps { get; set; } = [];

    /// <summary>Settings of a newer version. They are kept, so that going back and forth between versions loses nothing.</summary>
    [System.Text.Json.Serialization.JsonExtensionData] public Dictionary<string, JsonElement>? Unknown { get; set; }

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

    public string EffectiveDataDirectory => FolderMissing || string.IsNullOrWhiteSpace(DataDirectory) ? DefaultDirectory : DataDirectory;
    /// <summary>The chosen folder cannot be used this time, for example because its drive is not connected. The choice is kept.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool FolderMissing { get; set; }

    /// <summary>What happened to a damaged file at the start: "" nothing, "backup" the copy was used, "lost" there was none, "held" it is sound but could not be read.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string Damage { get; private set; } = "";

    public static AppSettings Load() => Load(SettingsPath);

    internal static AppSettings Load(string path)
    {
        if (!File.Exists(path) && !File.Exists(path + ".bak")) return new AppSettings { AskAdmin = true, FirstUsedUtc = DateTime.UtcNow };
        if (Read(path, out bool damaged) is { } settings)
        {
            // The first start after an update from a version that made no copy.
            if (!File.Exists(path + ".bak")) try { File.Copy(path, path + ".bak"); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return settings;
        }
        // Set aside, so that the next save neither writes over it nor makes it the copy.
        if (damaged) try { File.Move(path, path + ".damaged", overwrite: true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        if (Read(path + ".bak", out _) is { } copy) { copy.Damage = damaged || !File.Exists(path) ? "backup" : "held"; return copy; }
        return new AppSettings { Damage = damaged ? "lost" : "held", AskAdmin = damaged };
    }

    private static AppSettings? Read(string path, out bool damaged)
    {
        damaged = false;
        for (int attempt = 0; attempt < 30; attempt++)
        {
            try
            {
                if (!File.Exists(path)) return null;
                var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Options);
                damaged = settings is null;
                return settings is null ? null : Whole(settings);
            }
            catch (JsonException) { damaged = true; return null; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Thread.Sleep(100); } // a virus scanner holds it for a moment
        }
        return null;
    }

    /// <summary>"null" where a list or a text belongs, from a hand or another program, would be an error every second.</summary>
    private static AppSettings Whole(AppSettings s)
    {
        var standard = new AppSettings();
        foreach (var p in typeof(AppSettings).GetProperties().Where(p => p.CanWrite && p.GetValue(s) is null && p.GetValue(standard) is not null)) p.SetValue(s, p.GetValue(standard));
        if (s.BackgroundMinutes < 1) s.BackgroundMinutes = standard.BackgroundMinutes;
        return s;
    }

    public void Save() => Save(SettingsPath);

    internal void Save(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temp = path + ".tmp";
            // On the drive before it takes the place of the old file: otherwise a power cut leaves an empty one.
            using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write))
            {
                file.Write(JsonSerializer.SerializeToUtf8Bytes(this, Options));
                file.Flush(flushToDisk: true);
            }
            if (File.Exists(path))
            {
                try { File.Replace(temp, path, path + ".bak", ignoreMetadataErrors: true); return; }
                catch (IOException) { /* some file systems cannot; without a copy then */ }
            }
            File.Move(temp, path, overwrite: true);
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

public sealed class SilencedAlert
{
    /// <summary>Which drive or fan it is about.</summary>
    public string Subject { get; set; } = "";
    /// <summary>How bad it was then; anything worse is told again.</summary>
    public int Level { get; set; }
    /// <summary>Null = until the user turns it on again.</summary>
    public DateTime? UntilUtc { get; set; }
    public bool Holds(DateTime now) => UntilUtc is not { } until || now < until;
}

public sealed class MovedFolder
{
    /// <summary>Who may read it was kept, or has been decided since. Up to 1.0.0-beta.37 a moved folder took the permissions of its new drive.</summary>
    public bool AccessKnown { get; set; }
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
