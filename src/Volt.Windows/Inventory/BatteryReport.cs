using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace Volt.Windows.Inventory;

/// <summary>A time in which the PC slept on its battery.</summary>
/// <param name="LostPercent">Of a full charge.</param>
public readonly record struct BatterySleep(DateTime EndUtc, double Hours, double LostPercent)
{
    public double PerHour => LostPercent / Hours;
}

/// <summary>
/// What Windows notes about the battery by itself: how much went away in sleep and how long a charge lasts in real use. The same as
/// "powercfg /batteryreport"; that report also holds the serial number of the battery, which is not read.
/// </summary>
/// <param name="HoursInUse">How long a full charge lasted on average in the last weeks; null when the battery was hardly used.</param>
public sealed record BatteryReport(IReadOnlyList<BatterySleep> Sleeps, double? HoursInUse)
{
    /// <summary>Shorter ones say little: the gauge of a battery moves in steps, and going to sleep costs something itself.</summary>
    internal const double LongEnough = 3;
    /// <summary>A night of eight hours then costs a sixth of the battery and more.</summary>
    internal const double TooMuchPerHour = 2;
    private const double FewestHoursInUse = 2;
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/battery/2012";

    /// <summary>The usual loss per hour; null with fewer than two long sleeps, because one may have been something special.</summary>
    public double? UsualLossPerHour
    {
        get
        {
            var all = Sleeps.Select(s => s.PerHour).Order().ToList();
            return all.Count < 2 ? null : all.Count % 2 == 1 ? all[all.Count / 2] : (all[all.Count / 2 - 1] + all[all.Count / 2]) / 2;
        }
    }
    public bool DrainsInSleep => UsualLossPerHour >= TooMuchPerHour;

    private static long? Whole(XElement e, string name) => long.TryParse(e.Attribute(name)?.Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long v) ? v : null;
    private static double Hours(XElement e, string name)
    {
        try { return e.Attribute(name)?.Value is { Length: > 0 } s ? XmlConvert.ToTimeSpan(s).TotalHours : 0; }
        catch (Exception ex) when (ex is FormatException or OverflowException) { return 0; }
    }

    internal static BatteryReport? Parse(string xml)
    {
        XElement root;
        try { root = XElement.Parse(xml); } catch (XmlException) { return null; }
        var sleeps = new List<BatterySleep>();
        double hours = 0, lost = 0, full = 0;
        DateTime end = default;
        bool broken = false;
        void Close()
        {
            if (!broken && hours >= LongEnough && full > 0 && lost >= 0 && lost <= full) sleeps.Add(new(end, hours, lost / full * 100));
            (hours, lost, broken) = (0, 0, false);
        }
        foreach (var e in root.Descendants(Ns + "UsageEntry"))
        {
            // One night is several entries: modern standby turns into deep sleep and back.
            if (e.Attribute("EntryType")?.Value is not ("Suspend" or "ConnectedStandby") || e.Attribute("Ac")?.Value != "0") { Close(); continue; }
            // In 100 ns steps; where Windows got it wrong there stands a number of a million years.
            if (Whole(e, "Duration") is not (>= 0 and < 30 * TimeSpan.TicksPerDay and var ticks) || Whole(e, "Discharge") is not { } gone || Whole(e, "FullChargeCapacity") is not (> 0 and var size)) { broken = true; continue; }
            // More in it than before: the charger was connected while it slept.
            if (gone < -size / 50) broken = true;
            hours += TimeSpan.FromTicks(ticks).TotalHours;
            lost += gone;
            full = size;
            if (DateTime.TryParse(e.Attribute("Timestamp")?.Value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var at)) end = at + TimeSpan.FromTicks(ticks);
        }
        Close();

        // Days of the last weeks, by what was really used; the older ones stand there by the week.
        double used = 0, time = 0, now = 0;
        foreach (var h in root.Descendants(Ns + "HistoryEntry").TakeLast(30))
        {
            if (Whole(h, "FullChargeCapacity") is > 0 and var size) now = size;
            if (Whole(h, "ActiveDcEnergy") is not (> 0 and var energy) || Hours(h, "ActiveDcTime") is not (> 0 and <= 8 * 24 and var active)) continue;
            used += energy;
            time += active;
        }
        // Between 2 and 300 W. Some laptops tell Windows nonsense: in real reports stood 47 and 37,000 hours for one charge.
        return new(sleeps, time >= FewestHoursInUse && now > 0 && used / time is > 2000 and < 300_000 and var rate ? now / rate : null);
    }

    private static readonly Lock Gate = new();
    private static (DateTime At, BatteryReport? Report)? _last;

    /// <summary>Asks Windows, at most every ten minutes. Only for PCs with a battery.</summary>
    public static BatteryReport? Read()
    {
        lock (Gate)
        {
            if (_last is { } known && DateTime.UtcNow - known.At < TimeSpan.FromMinutes(10)) return known.Report;
            BatteryReport? report = null;
            string file = Path.Combine(Path.GetTempPath(), $"volt-battery-{Guid.NewGuid():N}.xml");
            try
            {
                Optimization.Shell.Run("powercfg.exe", $"/batteryreport /xml /output \"{file}\"", throwOnError: false, timeoutMs: 30_000);
                if (File.Exists(file)) report = Parse(File.ReadAllText(file));
            }
            catch (Exception) { /* nothing is said about it then */ }
            finally { try { File.Delete(file); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* Windows clears this folder */ } }
            _last = (DateTime.UtcNow, report);
            return report;
        }
    }
}
