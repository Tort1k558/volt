using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using Volt.Core.Model;

namespace Volt.Windows.Inventory;

/// <summary>
/// Picks a fixed whitelist of hardware-related records from the Windows System log for the time of a session.
/// Only the provider, the event id and the time are kept; message text, which may contain device paths or names,
/// is never read. Of errors of drives the number of the drive is looked at, to leave out mounted image files.
/// </summary>
public static class SystemEventCollector
{
    private sealed record Known(string Provider, int[] Ids, string RuleId, Severity Severity);

    private static readonly Known[] Whitelist =
    [
        new("Microsoft-Windows-WHEA-Logger", [17, 19, 47], "winlog.whea-corrected", Severity.Warning),
        new("Microsoft-Windows-WHEA-Logger", [1, 18, 20], "winlog.whea-fatal", Severity.Critical),
        new("Microsoft-Windows-Kernel-Processor-Power", [37], "winlog.cpu-firmware-limit", Severity.Warning),
        new("Display", [4101], "winlog.display-reset", Severity.Warning),
        new("disk", [7, 11, 51, 153, 154], "winlog.disk-error", Severity.Warning),
        new("Microsoft-Windows-Resource-Exhaustion-Detector", [2004], "winlog.low-memory", Severity.Warning),
        new("Microsoft-Windows-Kernel-Power", [42], "winlog.sleep", Severity.Info),
        new("Microsoft-Windows-Kernel-Power", [107], "winlog.resume", Severity.Info),
    ];

    public const int MaxEvents = 200;

    /// <summary>Returns events between the first and the last frame of the session, placed on its monotonic time axis.</summary>
    public static List<SessionEvent> Collect(long[] frameUtcMs, long[] frameOffsetsMs, int maxEvents = MaxEvents)
    {
        var result = new List<SessionEvent>();
        if (frameUtcMs.Length == 0 || frameUtcMs.Length != frameOffsetsMs.Length) return result;

        var from = DateTimeOffset.FromUnixTimeMilliseconds(frameUtcMs[0]).UtcDateTime;
        var to = DateTimeOffset.FromUnixTimeMilliseconds(frameUtcMs[^1]).UtcDateTime;
        string providers = string.Join(" or ", Whitelist.Select(k => k.Provider).Distinct().Select(p => $"@Name='{p}'"));
        string query = string.Format(CultureInfo.InvariantCulture,
            "*[System[Provider[{0}] and TimeCreated[@SystemTime>='{1:yyyy-MM-ddTHH:mm:ss.fffZ}' and @SystemTime<='{2:yyyy-MM-ddTHH:mm:ss.fffZ}']]]",
            providers, from, to);

        try
        {
            using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName, query));
            List<DiskSeen>? drives = null;
            while (result.Count < maxEvents && reader.ReadEvent() is { } record)
            {
                using (record)
                {
                    var known = Whitelist.FirstOrDefault(k => k.Provider == record.ProviderName && k.Ids.Contains(record.Id));
                    if (known is null || record.TimeCreated is null) continue;
                    var drive = known.Provider == "disk" ? DiskErrors.Which(drives ??= DiskErrors.Seen(), DiskErrors.NumberOf(record), record.TimeCreated.Value.ToUniversalTime()) : null;
                    if (drive is { } d && DiskErrors.Virtual(d.Bus)) continue;
                    long utcMs = new DateTimeOffset(record.TimeCreated.Value.ToUniversalTime()).ToUnixTimeMilliseconds();
                    long offset = OffsetAt(frameUtcMs, frameOffsetsMs, utcMs);
                    var ev = new SessionEvent
                    {
                        Kind = EventKind.System, RuleId = known.RuleId, RuleVersion = 1, Severity = known.Severity,
                        StartMs = offset, EndMs = offset,
                    };
                    ev.Facts["provider"] = known.Provider;
                    ev.Facts["id"] = record.Id.ToString(CultureInfo.InvariantCulture);
                    if (drive is { } found)
                    {
                        ev.Facts["drive"] = DiskErrors.NameOf(found, drives!);
                        if (DiskErrors.Removable(found.Bus)) ev.Facts["removable"] = "1";
                    }
                    result.Add(ev);
                }
            }
        }
        catch (Exception)
        {
            // The log may be unreadable under some policies. Events are an addition, not a requirement.
        }
        return result;
    }

    /// <summary>Maps wall-clock time to the session's monotonic axis through the nearest recorded frame.</summary>
    internal static long OffsetAt(long[] frameUtcMs, long[] frameOffsetsMs, long utcMs)
    {
        int index = Array.BinarySearch(frameUtcMs, utcMs);
        if (index < 0) index = ~index;
        if (index >= frameUtcMs.Length) index = frameUtcMs.Length - 1;
        if (index > 0 && Math.Abs(frameUtcMs[index - 1] - utcMs) <= Math.Abs(frameUtcMs[index] - utcMs)) index--;
        return Math.Clamp(frameOffsetsMs[index] + (utcMs - frameUtcMs[index]), frameOffsetsMs[0], frameOffsetsMs[^1]);
    }
}
