using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Xml.Linq;

namespace Volt.Windows.Inventory;

/// <summary>One Windows start as measured by Windows itself (Diagnostics-Performance event 100).</summary>
public sealed record BootRecord(DateTime TimeUtc, double TotalSeconds, double MainPathSeconds, double PostBootSeconds);

/// <summary>A program, driver or service that Windows reported as slowing the start (events 101–110), summed.</summary>
public sealed record BootDegrader(string Name, int Boots, double WorstSeconds, double TotalSeconds, string Path = "")
{
    /// <summary>Two seconds once are nothing; named are programs that cost much or do it repeatedly.</summary>
    public bool Matters => WorstSeconds >= 5 || WorstSeconds >= 2 && Boots >= 2;

    private static readonly HashSet<string> Common = new(["update", "updater", "setup", "launcher", "helper", "uninstall"], StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Whether this is the program a start-up entry launches: the same file, or a file in the folder of the program the
    /// entry starts (Steam starts "steamwebhelper", Discord starts through "Update.exe").
    /// </summary>
    public bool BelongsTo(string entryName, string command)
    {
        string file = System.IO.Path.GetFileName(Path);
        // Many programs have an "Update.exe"; with such a name only the whole path tells whose it is.
        bool common = Common.Contains(System.IO.Path.GetFileNameWithoutExtension(file));
        if (file.Length > 4 && command.Contains(common ? Path : "\\" + file, StringComparison.OrdinalIgnoreCase)) return true;
        if (System.IO.Path.GetFileNameWithoutExtension(file) is { Length: > 2 } stem && stem.Equals(entryName, StringComparison.OrdinalIgnoreCase)) return true;
        string start = command.TrimStart('"', ' ');
        int end = start.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (end < 0 || System.IO.Path.GetDirectoryName(start[..end]) is not { Length: > 3 } folder) return false;
        // Folders shared by many programs say nothing.
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        return !folder.StartsWith(windows, StringComparison.OrdinalIgnoreCase) && Path.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// Boot times and the programs that delayed them, from the Microsoft-Windows-Diagnostics-Performance log. The log is
/// readable for administrators only; without rights <see cref="Read"/> returns null.
/// </summary>
public static class BootPerformance
{
    internal const string Log = "Microsoft-Windows-Diagnostics-Performance/Operational";

    /// <summary>
    /// What the BIOS needed at the last start, before Windows began to load; the Task Manager calls it "last BIOS time". A new PC may
    /// spend a minute there, and Windows counts none of it. Null when the BIOS does not tell. Needs no administrator rights.
    /// </summary>
    public static double? FirmwareSeconds()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Power");
            return Firmware(key?.GetValue("FwPOSTTime"));
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return null; }
    }

    internal static double? Firmware(object? ms) => ms is int and > 0 and < 900_000 and var n ? n / 1000.0 : null;
    public const double SlowFirmware = 30;

    public static (List<BootRecord> Boots, List<BootDegrader> Degraders)? Read(int days = 60)
    {
        try
        {
            var boots = new List<BootRecord>();
            var raw = new List<(string Name, double Seconds, DateTime Time, string Path)>();
            long ms = days * 86_400_000L;
            var query = new EventLogQuery(Log, PathType.LogName,
                $"*[System[(EventID=100 or (EventID>=101 and EventID<=110)) and TimeCreated[timediff(@SystemTime) <= {ms}]]]");
            using var reader = new EventLogReader(query);
            for (var e = reader.ReadEvent(); e is not null; e = reader.ReadEvent())
            {
                using (e)
                {
                    var data = Data(e.ToXml());
                    var time = e.TimeCreated?.ToUniversalTime() ?? DateTime.MinValue;
                    if (e.Id == 100)
                    {
                        double Sec(string k) => data.TryGetValue(k, out var v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x / 1000 : double.NaN;
                        boots.Add(new BootRecord(time, Sec("BootTime"), Sec("MainPathBootTime"), Sec("BootPostBootTime")));
                    }
                    else
                    {
                        string name = data.GetValueOrDefault("FriendlyName") is { Length: > 0 } f ? f : data.GetValueOrDefault("Name") ?? "";
                        if (name.Length == 0) continue;
                        double degr = double.TryParse(data.GetValueOrDefault("DegradationTime"), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d / 1000 : 0;
                        raw.Add((name, degr, time, data.GetValueOrDefault("Path") ?? ""));
                    }
                }
            }
            return (boots.OrderByDescending(b => b.TimeUtc).ToList(), Summarize(raw));
        }
        catch (EventLogNotFoundException) { return ([], []); } // this Windows keeps no such log; administrator rights would not help
        catch (UnauthorizedAccessException) { return null; }
        catch (EventLogException) { return null; }
    }

    internal static List<BootDegrader> Summarize(IEnumerable<(string Name, double Seconds, DateTime Time, string Path)> raw) =>
        raw.GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => new BootDegrader(g.First().Name, g.Select(x => x.Time).Distinct().Count(), g.Max(x => x.Seconds), g.Sum(x => x.Seconds), g.MaxBy(x => x.Time).Path))
            .OrderByDescending(d => d.TotalSeconds).ToList();

    internal static Dictionary<string, string> Data(string xml)
    {
        XNamespace ns = "http://schemas.microsoft.com/win/2004/08/events/event";
        return XDocument.Parse(xml).Descendants(ns + "Data")
            .Where(d => d.Attribute("Name") is not null)
            .GroupBy(d => d.Attribute("Name")!.Value)
            .ToDictionary(g => g.Key, g => g.First().Value);
    }

    /// <summary>Main path (until the desktop) above 30 s, or programs still loading for more than 60 s after it.</summary>
    public const double SlowMainPath = 30, SlowPostBoot = 60;
}
