using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Volt.Windows.Inventory;

public sealed record UpdateAttempt(DateTime TimeUtc, string Title, bool Installed, uint Code);

/// <param name="Kind">space, store, network, service, driver, newer, locked or other: what the error code says about the cause.</param>
public sealed record FailingUpdate(string Title, int Times, uint Code, DateTime LastUtc, string Kind);

/// <summary>An update that Windows tries to install again and again. The settings show a number and "Retry"; the number names the cause.</summary>
public static partial class UpdateFailures
{
    public const int Days = 30;
    /// <summary>Nothing is wrong any more when Windows has stopped trying.</summary>
    private const int Recent = 14;

    public static List<UpdateAttempt> Read()
    {
        var list = new List<UpdateAttempt>();
        using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName,
            $"*[System[Provider[@Name='Microsoft-Windows-WindowsUpdateClient'] and (EventID=19 or EventID=20) and TimeCreated[timediff(@SystemTime) <= {Days * 86_400_000L}]]]"));
        for (var e = reader.ReadEvent(); e is not null; e = reader.ReadEvent())
            using (e) if (Parse(e.Id, e.TimeCreated?.ToUniversalTime() ?? default, e.ToXml()) is { } a) list.Add(a);
        return list;
    }

    internal static UpdateAttempt? Parse(int id, DateTime utc, string xml)
    {
        var data = BootPerformance.Data(xml);
        string title = data.GetValueOrDefault("updateTitle", "").Trim(), code = data.GetValueOrDefault("errorCode", "");
        uint number = 0;
        if (code.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) _ = uint.TryParse(code[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out number);
        else if (long.TryParse(code, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long n)) number = unchecked((uint)n);
        return title.Length == 0 || id == 20 && number == 0 ? null : new(utc, title, id == 19, number);
    }

    /// <summary>
    /// The one that fails most. Once is chance, and several times within an hour are one attempt. A later success ends it, also that of
    /// the next month: its title differs in the numbers only.
    /// </summary>
    internal static FailingUpdate? Judge(IEnumerable<UpdateAttempt> attempts, DateTime nowUtc) =>
        attempts.Where(a => !App().IsMatch(a.Title)).GroupBy(a => Numbers().Replace(a.Title, "#"), StringComparer.OrdinalIgnoreCase)
            .Select(g => (Failed: g.Where(a => !a.Installed).OrderBy(a => a.TimeUtc).ToList(), Success: g.Where(a => a.Installed).Select(a => a.TimeUtc).DefaultIfEmpty(DateTime.MinValue).Max()))
            .Select(g => g.Failed.Where(a => a.TimeUtc > g.Success).ToList())
            .Where(f => f.Count >= 2 && f[^1].TimeUtc - f[0].TimeUtc >= TimeSpan.FromHours(1) && nowUtc - f[^1].TimeUtc <= TimeSpan.FromDays(Recent))
            .Select(f => new FailingUpdate(f[^1].Title, f.Count, f[^1].Code, f[^1].TimeUtc, Kind(f[^1].Code)))
            .OrderBy(f => f.Kind == "newer").ThenByDescending(f => f.Times).FirstOrDefault();

    /// <summary>Only codes that mean one thing; everything else is told as "other" and not guessed.</summary>
    internal static string Kind(uint code) => code switch
    {
        0x80070070 => "space",
        0x80073712 or 0x80073701 or 0x8007371B or 0x800F081F or 0x800F0831 or 0x80070570 => "store",
        0x80072EE2 or 0x80072EE7 or 0x80072EFD or 0x80072EFE or 0x80D02002 or 0x8024402C or 0x80244022 => "network",
        0x80070422 => "service",
        0xC1900101 => "driver",
        0x80070103 => "newer",
        0x80070020 => "locked",
        _ => "other",
    };

    /// <summary>Apps of the Store ("9NBLGGH4NNS1-Microsoft.App") fail while they are open and are updated later.</summary>
    [GeneratedRegex(@"^[0-9A-Z]{12}-\S")]
    private static partial Regex App();
    [GeneratedRegex(@"\d+")]
    private static partial Regex Numbers();
}
