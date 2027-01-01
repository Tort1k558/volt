using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Volt.Windows.Inventory;

/// <param name="Device">What woke the PC as Windows names it, "" when it does not say.</param>
/// <param name="Timer">The task or program that had set an alarm, "" when it was none.</param>
public sealed record WakeUp(DateTime SleptUtc, DateTime WokeUtc, string Device, string Timer)
{
    /// <summary>2 to 4 = sleep, 5 = hibernation, 6 = shutdown: with Fast Startup that is written down like a sleep; 0 = unknown.</summary>
    public int Target { get; init; }
    public bool FromSleep => Target != 6;
}

/// <param name="Kind">timer, network or device.</param>
public sealed record Waker(string Kind, string Name, int Times, DateTime LastUtc);

/// <summary>"Who wakes my PC?" Windows notes it at every wake-up and shows it nowhere but in its log.</summary>
public static partial class WakeUps
{
    public const int Days = 14;
    private const int Often = 3;
    /// <summary>Somebody who has just sent the PC to sleep does not want it back at once.</summary>
    private static readonly TimeSpan AtOnce = TimeSpan.FromMinutes(2);

    public static List<WakeUp> Read(int days = Days)
    {
        var list = new List<WakeUp>();
        using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName,
            $"*[System[Provider[@Name='Microsoft-Windows-Power-Troubleshooter'] and EventID=1 and TimeCreated[timediff(@SystemTime) <= {days * 86_400_000L}]]]"));
        for (var e = reader.ReadEvent(); e is not null; e = reader.ReadEvent())
            using (e) if (Parse(e.ToXml()) is { } w) list.Add(w);
        return list;
    }

    /// <summary>By the names of the fields: their order has changed twice.</summary>
    internal static WakeUp? Parse(string xml)
    {
        var data = XElement.Parse(xml).Descendants().Where(x => x.Name.LocalName == "Data" && x.Attribute("Name") is not null).GroupBy(x => x.Attribute("Name")!.Value).ToDictionary(g => g.Key, g => g.First().Value.Trim());
        if (!Time("SleepTime", out var slept) || !Time("WakeTime", out var woke)) return null;
        return new(slept, woke, data.GetValueOrDefault("WakeSourceText", ""), TimerOf(data.GetValueOrDefault("WakeTimerOwner", ""), data.GetValueOrDefault("WakeTimerContext", ""))) { Target = int.TryParse(data.GetValueOrDefault("TargetState"), out int state) ? state : 0 };
        bool Time(string name, out DateTime utc) => DateTime.TryParse(data.GetValueOrDefault(name), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out utc);
    }

    /// <summary>"Windows will execute 'NT TASK\Folder\Name' scheduled task that requested waking the computer", in the language of Windows; or only a program.</summary>
    private static string TimerOf(string owner, string context) =>
        Task().Match(context) is { Success: true } m ? m.Groups[1].Value.Trim('\\') : owner.Length > 0 ? owner[(owner.LastIndexOf('\\') + 1)..] : context;

    [GeneratedRegex(@"NT TASK\\([^'""\u201C\u201D\u2018\u2019\u00BB]+)")]
    private static partial Regex Task();
    [GeneratedRegex(@"ethernet|network|wi-?fi|wireless|wlan|gigabit|\bGbE\b|\bLAN\b|сетев", RegexOptions.IgnoreCase)]
    private static partial Regex Card();

    /// <summary>The one that does it most often; null when nobody does it often enough to be more than chance.</summary>
    internal static Waker? Judge(IEnumerable<WakeUp> all) =>
        all.Select(w => (Wake: w, Kind: w.Timer.Length > 0 ? "timer" : w.Device.Length == 0 ? "" : Card().IsMatch(w.Device) ? "network" : w.FromSleep && w.WokeUtc - w.SleptUtc < AtOnce ? "device" : ""))
            .Where(w => w.Kind.Length > 0).GroupBy(w => w.Kind)
            .Select(g => new Waker(g.Key, string.Join(", ", g.GroupBy(w => g.Key == "timer" ? w.Wake.Timer : w.Wake.Device).OrderByDescending(n => n.Count()).Take(2).Select(n => n.Key)), g.Count(), g.Max(w => w.Wake.WokeUtc)))
            .Where(w => w.Times >= Often).MaxBy(w => w.Times);
}
