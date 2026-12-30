namespace Volt.Desktop.Services;

/// <summary>
/// Decides whether something is worth a notification. Whoever is told the same every few minutes switches notifications off
/// and misses the one that matters.
/// </summary>
internal sealed class AlertPolicy
{
    /// <summary>Processors jump over a limit for a moment all the time; only what lasts is heat.</summary>
    public static readonly TimeSpan Lasting = TimeSpan.FromSeconds(10);
    /// <summary>So long it must have been quiet before the next time counts as a new one.</summary>
    public static readonly TimeSpan Quiet = TimeSpan.FromMinutes(1);
    /// <summary>Not more often than this, even when it begins anew.</summary>
    public static readonly TimeSpan Apart = TimeSpan.FromMinutes(10);
    /// <summary>What simply stays as it is, for example a processor made to run at its limit.</summary>
    public static readonly TimeSpan Reminder = TimeSpan.FromHours(2);

    private sealed class State { public DateTime? Since, LastHit, Told; public bool Known; }
    private readonly Dictionary<string, State> _states = [];
    private State Of(string key) => _states.TryGetValue(key, out var s) ? s : _states[key] = new();

    /// <summary>A value above its limit, asked again and again. True when the user should be told now.</summary>
    /// <param name="lasting">How long it has to last; <see cref="Lasting"/> when nothing is said.</param>
    public bool Lasts(string key, bool hit, DateTime now, TimeSpan? lasting = null)
    {
        var s = Of(key);
        if (!hit)
        {
            s.Since = null;
            if (s.LastHit is { } last && now - last >= Quiet) s.Known = false;
            return false;
        }
        s.LastHit = now;
        s.Since ??= now;
        if (now - s.Since < (lasting ?? Lasting) || now - s.Told < (s.Known ? Reminder : Apart)) return false;
        (s.Known, s.Told) = (true, now);
        return true;
    }

    /// <summary>At its own limit a processor protects itself, and some touch it under every full load; a minute of it is worth a word.</summary>
    public static readonly TimeSpan AtOwnLimit = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Many laptops, small cards and the fastest processors are built to work at their limit for hours, and the driver calls them
    /// throttled all that time, so nothing tells a healthy one from a dusty one. Hearing it once a day is enough to look.
    /// </summary>
    /// <param name="told">When it was told last, by key; kept in the settings, or every start of Volt would tell it again.</param>
    public bool AtLimit(string key, bool hit, DateTime now, IDictionary<string, DateTime> told)
    {
        if (!Lasts(key, hit, now, AtOwnLimit) || told.TryGetValue(key, out var last) && now >= last && now - last < TimeSpan.FromDays(1)) return false;
        told[key] = now;
        return true;
    }

    /// <summary>By the limit of this very part where it is known, otherwise by the number from the settings.</summary>
    public static (bool Hit, TimeSpan Lasting) TooHot(double? celsius, double? ownLimit, double general) =>
        ownLimit is { } own ? (celsius >= own - 1, AtOwnLimit) : (celsius >= general, Lasting);

    /// <summary>A single event or a lasting state. True the first time and then after <paramref name="again"/>.</summary>
    public bool Now(string key, TimeSpan again, DateTime now)
    {
        var s = Of(key);
        if (now - s.Told < again) return false;
        s.Told = now;
        return true;
    }

    /// <summary>What to tell about events from the log of Windows: a key to tell the same only once, and the text.</summary>
    internal static List<(string Key, string Rule, string Text, string Subject)> Of(IEnumerable<Volt.Core.Model.SessionEvent> events)
    {
        var list = new List<(string Key, string Rule, string Text, string Subject)>();
        foreach (var e in events)
        {
            if (e.RuleId is not ("winlog.whea-corrected" or "winlog.whea-fatal" or "winlog.display-reset" or "winlog.disk-error")) continue;
            var found = (Key: "event:" + e.RuleId, e.RuleId, Text: Infrastructure.Loc.T(e.RuleId + ".title") + ". " + Infrastructure.Loc.T("alert.see"), Subject: "");
            if (e.RuleId == "winlog.disk-error")
            {
                bool hard = e.Facts.TryGetValue("id", out var id) && int.TryParse(id?.ToString(), out int n) && Volt.Windows.Inventory.DiskErrors.ByHardware(n);
                // Somebody has taken out a stick or an external drive; there is nothing to do about it.
                if (!hard && e.Facts.ContainsKey("removable")) continue;
                string drive = e.Facts.TryGetValue("drive", out var name) ? name?.ToString() ?? "" : "";
                if (hard) found = ("event:disk-hard:" + drive, e.RuleId, drive.Length > 0 ? Infrastructure.Loc.F("alert.diskError.hard", drive) : Infrastructure.Loc.T("alert.diskError.hard.unknown"), drive);
                else if (drive.Length > 0) found = (found.Key + ":" + drive, e.RuleId, Infrastructure.Loc.F("alert.diskError", drive), drive);
            }
            if (!list.Exists(x => x.Key == found.Key)) list.Add(found);
        }
        return list;
    }

    /// <summary>Corrected errors can come by the thousand and all say the same; a reset of the graphics driver is news each time.</summary>
    public static TimeSpan EventsApart(string rule) => rule switch
    {
        "winlog.whea-corrected" => TimeSpan.FromHours(6),
        "winlog.disk-error" => TimeSpan.FromHours(1),
        _ => Apart,
    };
}
