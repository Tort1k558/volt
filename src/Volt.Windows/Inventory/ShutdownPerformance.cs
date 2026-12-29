using System.Diagnostics.Eventing.Reader;
using System.Globalization;

namespace Volt.Windows.Inventory;

/// <param name="Seconds">Median of the last shutdowns; NaN when there are none.</param>
/// <param name="Culprits">Programs, services and drivers that Windows blamed, the worst first.</param>
public sealed record ShutdownReport(double Seconds, int Measured, IReadOnlyList<string> Culprits)
{
    /// <summary>Ten to twenty seconds are ordinary.</summary>
    public bool Slow => Seconds >= 30;
}

/// <summary>
/// "Why does my computer take so long to shut down?" Windows measures every shutdown and names who held it up, in the same log as the
/// starts (events 200 to 203). Administrators only.
/// </summary>
public static class ShutdownPerformance
{
    private const int Last = 5;

    public static ShutdownReport? Read(int days = 60)
    {
        try
        {
            var times = new List<(DateTime Time, double Seconds)>();
            var blamed = new List<(string Name, double Seconds, DateTime Time, string Path)>();
            using var reader = new EventLogReader(new EventLogQuery(BootPerformance.Log, PathType.LogName, $"*[System[EventID>=200 and EventID<=203 and TimeCreated[timediff(@SystemTime) <= {days * 86_400_000L}]]]"));
            for (var e = reader.ReadEvent(); e is not null; e = reader.ReadEvent())
                using (e) Take(e.Id, e.TimeCreated?.ToUniversalTime() ?? DateTime.MinValue, BootPerformance.Data(e.ToXml()), times, blamed);
            return Summarize(times, blamed);
        }
        catch (EventLogNotFoundException) { return new(double.NaN, 0, []); }
        catch (UnauthorizedAccessException) { return null; }
        catch (EventLogException) { return null; }
    }

    internal static void Take(int id, DateTime time, Dictionary<string, string> data, List<(DateTime, double)> times, List<(string, double, DateTime, string)> blamed)
    {
        double? Seconds(string name) => double.TryParse(data.GetValueOrDefault(name), NumberStyles.Float, CultureInfo.InvariantCulture, out double ms) ? ms / 1000 : null;
        if (id == 200) { if (Seconds("ShutdownTime") is { } s) times.Add((time, s)); return; }
        string name = data.GetValueOrDefault("FriendlyName") is { Length: > 0 } f ? f : data.GetValueOrDefault("Name") ?? "";
        if (name.Length > 0) blamed.Add((name, Seconds("DegradationTime") ?? 0, time, data.GetValueOrDefault("Path") ?? ""));
    }

    internal static ShutdownReport Summarize(List<(DateTime Time, double Seconds)> times, List<(string Name, double Seconds, DateTime Time, string Path)> blamed)
    {
        var last = times.OrderByDescending(t => t.Time).Take(Last).ToList();
        if (last.Count == 0) return new(double.NaN, 0, []);
        // Who held up a shutdown long ago and does not any more is not to blame.
        var since = last[^1].Time.AddMinutes(-10);
        var names = BootPerformance.Summarize(blamed.Where(b => b.Time >= since && b.Seconds >= 1)).Take(3).Select(d => d.Name).ToList();
        return new(last.Select(t => t.Seconds).Order().ElementAt(last.Count / 2), last.Count, names);
    }

    /// <summary>Whether Windows overwrites the page file at every shutdown. Needs no administrator rights.</summary>
    public static bool WipesPageFile()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management");
            return key?.GetValue("ClearPageFileAtShutdown") is int and not 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return false; }
    }
}
