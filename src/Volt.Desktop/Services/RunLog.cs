using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using Volt.Windows.Crashes;

namespace Volt.Desktop.Services;

/// <param name="Kind">
/// "pc": the PC went down; "shutdown": Windows was shut down before Volt had finished; "crashed": Volt itself; "killed":
/// something ended it from outside; "unknown": the logs of Windows say nothing.
/// </param>
/// <param name="Detail">For a crash the module and code.</param>
public sealed record RunEnd(string Kind, string Detail = "")
{
    /// <summary>
    /// A note about a running test is older than the last start of Windows. That alone proves nothing: Volt may have been closed, and the
    /// PC restarted hours later. Null = Volt had ended properly.
    /// </summary>
    public static bool PcWentDown(RunEnd? end) => end is { Kind: "pc" or "unknown" };
}

/// <summary>
/// Notes when Volt started and how it ended. While it runs a marker file is touched every minute; a proper exit removes it.
/// A marker that is still there at the next start means the end was not proper.
/// </summary>
public sealed class RunLog : IDisposable
{
    public const string FileName = "volt.log", MarkerName = "running.txt";
    private const int MostLines = 300;
    private readonly string _log, _marker;
    private Timer? _timer;

    public RunLog(string directory) => (_log, _marker) = (Path.Combine(directory, FileName), Path.Combine(directory, MarkerName));

    /// <summary>Last sign of life of the previous run when it did not end properly.</summary>
    public DateTime? Unfinished { get; private set; }

    public void Begin(string version, bool elevated)
    {
        try
        {
            if (File.Exists(_marker)) Unfinished = File.GetLastWriteTimeUtc(_marker);
            if (File.Exists(_log) && File.ReadAllLines(_log) is { Length: > MostLines } lines) File.WriteAllLines(_log, lines[^(MostLines / 2)..]);
            File.WriteAllText(_marker, Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
            Write($"started {version}{(elevated ? ", administrator" : "")}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
        _timer = new(_ => { try { File.SetLastWriteTimeUtc(_marker, DateTime.UtcNow); } catch (Exception) { /* next minute */ } }, null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
    }

    public void Note(RunEnd end) => Write($"the run before did not end properly: {end.Kind} {end.Detail}".TrimEnd());

    /// <param name="reason">"closed" by the user or "windows" (sign-out, shutdown).</param>
    public void End(string reason)
    {
        Dispose();
        Write("ended: " + reason);
        try { File.Delete(_marker); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private void Write(string text)
    {
        try { File.AppendAllText(_log, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {text}{Environment.NewLine}"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* a note is not worth an error */ }
    }

    public void Dispose() { _timer?.Dispose(); _timer = null; }

    // ---- what happened ----
    public static RunEnd Judge(DateTime lastAliveUtc)
    {
        var history = StopHistory.Read(60);
        return Judge(lastAliveUtc, history.BootsUtc, history.UnexpectedUtc, CrashAfter(lastAliveUtc));
    }

    internal static RunEnd Judge(DateTime lastAliveUtc, IReadOnlyList<DateTime> boots, IReadOnlyList<DateTime> unexpected, string? crash)
    {
        // A crash that Windows has noted for Volt itself is the surest sign.
        if (crash is not null) return new("crashed", crash);
        if (boots.Count == 0) return new("unknown");
        if (boots.Where(b => b > lastAliveUtc).Order().Cast<DateTime?>().FirstOrDefault() is not { } boot) return new("killed");
        // Windows notes an unexpected stop shortly after the next start.
        return new(unexpected.Any(u => u >= boot.AddMinutes(-1) && u < boot.AddHours(1)) ? "pc" : "shutdown");
    }

    /// <summary>"module code" when Windows noted a crash or a hang of Volt.exe within two minutes of the last sign of life.</summary>
    private static string? CrashAfter(DateTime lastAliveUtc)
    {
        try
        {
            string from = lastAliveUtc.AddSeconds(-5).ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture), to = lastAliveUtc.AddMinutes(2).ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
            using var reader = new EventLogReader(new EventLogQuery("Application", PathType.LogName,
                $"*[System[(EventID=1000 or EventID=1002) and TimeCreated[@SystemTime>='{from}' and @SystemTime<='{to}']]]"));
            while (reader.ReadEvent() is { } e)
                using (e)
                {
                    string Part(int i) => e.Properties.Count > i ? e.Properties[i].Value?.ToString() ?? "" : "";
                    if (!Part(0).Equals("Volt.exe", StringComparison.OrdinalIgnoreCase)) continue;
                    return e.Id == 1002 ? "not responding" : $"{Part(3)} {Part(6)}".Trim();
                }
        }
        catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException) { }
        return null;
    }
}
