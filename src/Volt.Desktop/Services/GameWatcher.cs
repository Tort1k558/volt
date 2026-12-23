using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Volt.Desktop.Services;

/// <param name="Large">Big enough for a game and not minimised.</param>
public readonly record struct WindowedProgram(int Pid, string Path, bool Large, bool Front);

/// <summary>
/// Decides whether a program is a game: it lies in the folder of a game library, is on Windows' own list of games, or on
/// the list of the user. Windows' list is what the Game Bar goes by; it also knows games in ordinary folders.
/// </summary>
public static class GameRules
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
        // Not games, although Windows sometimes lists them.
        "explorer", "chrome", "msedge", "msedgewebview2", "firefox", "opera", "brave", "vivaldi", "browser", "Discord", "Telegram", "WhatsApp", "Spotify",
        "obs64", "vlc", "mpc-hc64", "PotPlayerMini64", "Code", "Volt", "wallpaper32", "wallpaper64", "NVIDIA Overlay", "RadeonSoftware", "AMDRSServ",
        "ApplicationFrameHost", "TextInputHost", "SearchHost", "ShellExperienceHost", "StartMenuExperienceHost", "Taskmgr",
    };

    /// <summary>Draws all the time or often, but is no game.</summary>
    public static bool IsOrdinary(string name) => Launchers.Contains(name);

    public static string NameOf(string path) => Path.GetFileNameWithoutExtension(path);

    public static bool IsGame(WindowedProgram p, IReadOnlyCollection<string> own, IReadOnlySet<string> windowsList)
    {
        string name = NameOf(p.Path);
        if (own.Contains(name, StringComparer.OrdinalIgnoreCase)) return true;
        if (Launchers.Contains(name)) return false;
        if (LibraryMarkers.Any(m => p.Path.Contains(m, StringComparison.OrdinalIgnoreCase)))
            return !p.Path.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) || p.Path.Contains("Game", StringComparison.OrdinalIgnoreCase);
        // Controller tools and the like are on Windows' list too, but have no large window.
        return p.Large && windowsList.Contains(p.Path);
    }

    /// <summary>The game to follow: the one in front, otherwise the present one, otherwise any.</summary>
    public static WindowedProgram? Choose(IReadOnlyList<WindowedProgram> games, int? current)
    {
        foreach (var g in games) if (g.Front) return g;
        foreach (var g in games) if (g.Pid == current) return g;
        return games.Count > 0 ? games[0] : null;
    }

    /// <summary>Paths of the games Windows has recognised for this user.</summary>
    public static HashSet<string> WindowsList()
    {
        var list = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var store = Registry.CurrentUser.OpenSubKey(@"System\GameConfigStore\Children");
            foreach (string id in store?.GetSubKeyNames() ?? [])
            {
                using var entry = store!.OpenSubKey(id);
                if (entry?.GetValue("MatchedExeFullPath") is string { Length: > 3 } path) list.Add(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { /* then only the folders count */ }
        return list;
    }
}

/// <summary>
/// Notices when a game starts and ends. Paths are only inspected in memory; only the name of the executable is kept, as the
/// name of the recording. Nothing but the path is asked of a program: games with an anti-cheat refuse more than that.
/// </summary>
public sealed class GameWatcher : IDisposable
{
    private readonly Func<IReadOnlyCollection<string>> _extraGames;
    private readonly System.Threading.Timer _timer;
    private HashSet<string> _windowsList = [];
    private DateTime _listRead;
    private int? _currentPid;
    private int _scanning;

    public GameWatcher(Func<IReadOnlyCollection<string>> extraGames)
    {
        _extraGames = extraGames;
        _timer = new System.Threading.Timer(_ => Scan(), null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
    }

    /// <summary>Name of the executable and process id of the game; raised on a timer thread.</summary>
    public event Action<string, int>? GameStarted;
    public event Action<string>? GameStopped;

    public string? CurrentGame { get; private set; }

    private void Scan()
    {
        if (Interlocked.Exchange(ref _scanning, 1) != 0) return;
        try
        {
            // Windows adds a game when it is started for the first time.
            if (DateTime.UtcNow - _listRead > TimeSpan.FromSeconds(20)) (_windowsList, _listRead) = (GameRules.WindowsList(), DateTime.UtcNow);
            var own = _extraGames();
            var programs = Programs();
            // What the user has named counts without a visible window as well.
            foreach (string name in own)
                foreach (var p in System.Diagnostics.Process.GetProcessesByName(name))
                    using (p) if (programs.All(x => x.Pid != p.Id)) programs.Add(new(p.Id, PathOf(p.Id) ?? name, false, false));
            var games = programs.Where(p => GameRules.IsGame(p, own, _windowsList)).ToList();
            var chosen = GameRules.Choose(games, _currentPid);
            if (_currentPid is { } pid)
            {
                // Its window may be hidden for a while; only the end of the process ends the game. Another one in front replaces it.
                if (Runs(pid) && (chosen is not { Front: true } other || other.Pid == pid)) return;
                string name = CurrentGame ?? "";
                _currentPid = null;
                CurrentGame = null;
                GameStopped?.Invoke(name);
                return; // the next one starts with the next look, when the recording of this one has been closed
            }
            if (chosen is not { } game) return;
            _currentPid = game.Pid;
            CurrentGame = GameRules.NameOf(game.Path);
            GameStarted?.Invoke(CurrentGame, game.Pid);
        }
        catch (Exception)
        {
            // Never let the watcher take the app down.
        }
        finally { Volatile.Write(ref _scanning, 0); }
    }

    /// <summary>Programs with a visible window. One walk over the windows, not one for every process.</summary>
    internal static List<WindowedProgram> Programs()
    {
        var found = new Dictionary<int, bool>();
        EnumWindows((window, _) =>
        {
            if (!IsWindowVisible(window) || GetWindowThreadProcessId(window, out int pid) == 0 || pid == Environment.ProcessId) return true;
            bool large = !IsIconic(window) && GetWindowRect(window, out var r) && r.Right - r.Left >= 640 && r.Bottom - r.Top >= 400;
            found[pid] = large || found.GetValueOrDefault(pid);
            return true;
        }, IntPtr.Zero);
        _ = GetWindowThreadProcessId(GetForegroundWindow(), out int front);
        var list = new List<WindowedProgram>();
        foreach (var (pid, large) in found) if (PathOf(pid) is { } path) list.Add(new(pid, path, large, pid == front));
        return list;
    }

    internal static string? PathOf(int pid)
    {
        const uint limitedInformation = 0x1000;
        IntPtr process = OpenProcess(limitedInformation, false, pid);
        if (process == IntPtr.Zero) return null;
        try
        {
            var text = new char[1024];
            int length = text.Length;
            return QueryFullProcessImageName(process, 0, text, ref length) ? new string(text, 0, length) : null;
        }
        finally { CloseHandle(process); }
    }

    private static bool Runs(int pid)
    {
        try { using var p = System.Diagnostics.Process.GetProcessById(pid); return !p.HasExited; }
        catch (ArgumentException) { return false; }
        catch (Win32Exception) { return true; } // it is there, but does not want to be asked
    }

    public void Dispose() => _timer.Dispose();

    private delegate bool WindowCallback(IntPtr window, IntPtr parameter);
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback, IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, [Out] char[] name, ref int length);
}
