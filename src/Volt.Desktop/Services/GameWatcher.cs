using System.Diagnostics;
using System.IO;

namespace Volt.Desktop.Services;

/// <summary>
/// Notices when a game starts: a windowed process whose executable lives in a game library folder (Steam, Epic,
/// GOG, Xbox, EA, Ubisoft, Battle.net) or is on the user's own list. Paths are only inspected in memory; only the
/// executable name is kept, as the session name.
/// </summary>
public sealed class GameWatcher : IDisposable
{
    private static readonly string[] LibraryMarkers =
    [
        @"\steamapps\common\", @"\Epic Games\", @"\GOG Games\", @"\GOG Galaxy\Games\", @"\XboxGames\", @"\WindowsApps\",
        @"\EA Games\", @"\Ubisoft Game Launcher\games\", @"\Battle.net\", @"\Riot Games\",
    ];

    private static readonly HashSet<string> Launchers = new(StringComparer.OrdinalIgnoreCase)
    {
        "steam", "steamwebhelper", "EpicGamesLauncher", "EpicWebHelper", "GalaxyClient", "EADesktop", "EABackgroundService", "upc",
        "UbisoftConnect", "Battle.net", "Agent", "RiotClientServices", "RiotClientUx", "CrashReportClient", "UnityCrashHandler64",
        "XboxPcApp", "GameBar", "gamingservices", "EasyAntiCheat", "BEService", "vgtray",
    };

    private readonly Func<IReadOnlyCollection<string>> _extraGames;
    private readonly System.Threading.Timer _timer;
    private int? _currentPid;

    public GameWatcher(Func<IReadOnlyCollection<string>> extraGames)
    {
        _extraGames = extraGames;
        _timer = new System.Threading.Timer(_ => Scan(), null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
    }

    /// <summary>Raised on a timer thread with the game's executable name.</summary>
    /// <summary>Executable name and process id of the game.</summary>
    public event Action<string, int>? GameStarted;
    public event Action<string>? GameStopped;

    public string? CurrentGame { get; private set; }

    private void Scan()
    {
        try
        {
            if (_currentPid is { } pid)
            {
                bool alive;
                try { using var p = Process.GetProcessById(pid); alive = !p.HasExited; }
                catch (ArgumentException) { alive = false; }
                if (!alive)
                {
                    string name = CurrentGame ?? "";
                    _currentPid = null;
                    CurrentGame = null;
                    GameStopped?.Invoke(name);
                }
                return;
            }

            var extra = _extraGames();
            foreach (var p in Process.GetProcesses())
            {
                using (p)
                {
                    if (p.Id == Environment.ProcessId || Launchers.Contains(p.ProcessName)) continue;
                    bool isGame = extra.Contains(p.ProcessName, StringComparer.OrdinalIgnoreCase);
                    if (!isGame)
                    {
                        if (p.MainWindowHandle == IntPtr.Zero) continue;
                        string? path;
                        try { path = p.MainModule?.FileName; }
                        catch (Exception) { continue; } // protected or 64/32-bit mismatch: not something we can identify
                        if (path is null || !LibraryMarkers.Any(m => path.Contains(m, StringComparison.OrdinalIgnoreCase))) continue;
                        if (path.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) && !path.Contains("Game", StringComparison.OrdinalIgnoreCase)) continue;
                        isGame = true;
                    }
                    if (!isGame) continue;
                    _currentPid = p.Id;
                    CurrentGame = Path.GetFileNameWithoutExtension(p.ProcessName);
                    GameStarted?.Invoke(CurrentGame, p.Id);
                    return;
                }
            }
        }
        catch (Exception)
        {
            // Never let the watcher take the app down.
        }
    }

    public void Dispose() => _timer.Dispose();
}
