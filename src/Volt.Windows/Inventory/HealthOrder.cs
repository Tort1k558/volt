namespace Volt.Windows.Inventory;

/// <summary>
/// Makes one list out of the answers of all checks: what says the same twice is told once, what matters most stands first, and findings
/// that may have the same cause know each other. Every check is written on its own and cannot do that.
/// </summary>
public static class HealthOrder
{
    /// <summary>
    /// Within a level: first what costs data, then what brings the PC down, what stops something from working, what makes it slow, and
    /// last what is only worth knowing. The beginning of a key; the first that fits counts.
    /// </summary>
    private static readonly string[] Weight =
    [
        "disk.failing", "disk.grown", "crash.blue", "crash.stops", "gpudriver.none", "disk.logged", "disk.errors", "disk.retried",
        "temp.cpu", "temp.gpu", "temp.disk", "cpu.slow", "kernel.", "memory.", "pagefile.off", "ram.aboveCrashes", "crash.gpu", "gpu.lost.crash",
        "update.space", "disk.lowSpace", "readonly.device", "usb.size", "battery.weak", "disk.cable", "devices.problems", "update.", "crash.program",
        "readonly.", "usb.flapping", "print.", "power.saver", "boot.slow", "ram.slow", "ram.sameChannel", "pcie.narrow", "shutdown.", "boot.firmware",
        "display.lowRefresh", "wake.", "battery.sleep", "battery.worn", "link.slow", "link.sata", "usb.slow", "display.chroma", "gpu.lost.",
        // not checked
        "access.admin", "log.unread", "disk.silent", "late", "failed", "temp.", "disk.none", "disk.unsure", "disk.unknown", "disk.noCounters", "boot.needsAdmin", "awake.needsAdmin", "ram.unknown", "ram.channels",
        // worth knowing, and all right
        "reboot.pending", "disk.settled", "disk.space", "ram.single", "rebar.", "ram.", "gpudriver.", "pcie.", "link.", "awake.", "hags.", "gamemode.", "power.", "battery.held",
        "uptime.", "crash.", "disk.", "devices.", "display.", "pagefile.", "boot.", "reboot.", "usb.last",
    ];

    internal static int WeightOf(string key) => Array.FindIndex(Weight, w => key.StartsWith(w, StringComparison.Ordinal)) is >= 0 and var at ? at : int.MaxValue;
    /// <summary>A drive that gets worse costs data while one reads about anything else.</summary>
    private static int LevelOf(HealthItem i) => i.Key == "disk.grown" ? 0 : i.Level switch { HealthLevel.Problem => 0, HealthLevel.Warning => 1, HealthLevel.NotChecked => 2, HealthLevel.Info => 3, _ => 4 };

    /// <param name="elevated">Whether Volt has administrator rights.</param>
    public static List<HealthItem> Finish(IEnumerable<HealthItem> found, bool elevated) =>
        Relate(Merge(found, elevated).OrderBy(LevelOf).ThenBy(i => WeightOf(i.Key)).ToList());

    /// <summary>What four checks said one after the other, each with words of its own: "needs administrator rights".</summary>
    private static readonly (string Key, string Check)[] ForAdministrators = [("temp.unavailable", "cpuheat"), ("disk.noCounters", "drives"), ("boot.needsAdmin", "boot"), ("awake.needsAdmin", "awake")];

    private static List<HealthItem> Merge(IEnumerable<HealthItem> found, bool elevated)
    {
        var items = found.ToList();
        bool Has(string key) => items.Any(i => i.Key == key);

        // A drive that reports errors, and whose errors Windows has written down: one drive, one finding, all reasons.
        foreach (var more in items.Where(i => i.Key is "disk.logged" or "disk.retried").ToList())
        {
            int at = items.FindIndex(i => i.Args.Length > 0 && (i.Subject.Length > 0 && more.Subject.Length > 0 ? HealthCheck.SamePart(i, more) : i.Args[0] == more.Args[0]) && (i.Key is "disk.failing" or "disk.grown" or "disk.errors" || i.Key == "disk.cable" && more.Key == "disk.retried"));
            if (at < 0) continue;
            items[at] = items[at] with { Reasons = [.. items[at].Reasons, new(more.Key["disk.".Length..], more.Args[1], more.Args[2])] };
            items.Remove(more);
        }
        // The update says what follows from the full drive, and both need the same.
        if (Has("update.space")) items.RemoveAll(i => i.Key == "disk.lowSpace");
        // "Too small" covers "switched off": the way out is the same.
        if (Has("memory.shortSmall")) items.RemoveAll(i => i.Key == "pagefile.off");
        // What depends on the log of Windows is named there already. All else that failed is one line, not one for each.
        if (Has("log.unread")) items.RemoveAll(i => i.Key == "boot.needsAdmin");
        var failed = items.Where(i => i.Key == "failed").ToList();
        var names = failed.SelectMany(UncheckedOf).Distinct().Where(n => !Has("log.unread") || !HealthCheck.OfLog.Contains(n)).ToArray();
        items.RemoveAll(failed.Contains);
        if (names.Length > 0) items.Add(failed[0] with { Args = [HealthCheck.Named(names)] });
        if (Has("reboot.pending")) items.RemoveAll(i => i.Key == "uptime.long");

        if (elevated) return items;
        var closed = ForAdministrators.Where(a => Has(a.Key)).ToList();
        if (closed.Count == 0) return items;
        items.RemoveAll(i => closed.Any(c => c.Key == i.Key));
        items.Add(new("system", "access.admin", HealthLevel.NotChecked, HealthCheck.Named([.. closed.Select(c => c.Check)])));
        return items;
    }

    /// <summary>Left: what one sees. Right: what can be behind it. Only pairs where the one is a known cause of the other.</summary>
    private static readonly (string[] Seen, string[] Behind)[] Together =
    [
        (["cpu.slow"], ["temp.cpu", "battery.weak", "power.saver"]),
        (["crash.blue", "crash.stops"], ["temp.cpu", "temp.gpu", "disk.failing", "disk.grown", "disk.errors", "disk.logged", "disk.retried", "gpu.lost.crash", "ram.aboveCrashes"]),
        (["crash.gpu"], ["temp.gpu", "gpudriver.old", "gpu.lost.crash"]),
        (["memory."], ["kernel.", "pagefile.off"]),
        (["boot.slow"], ["disk.failing", "disk.grown", "disk.errors", "disk.logged", "disk.retried", "disk.lowSpace"]),
        (["update."], ["disk.lowSpace", "reboot.pending"]),
    ];

    private static List<HealthItem> Relate(List<HealthItem> items)
    {
        static bool In(string[] keys, HealthItem i) => i.Level is not (HealthLevel.Ok or HealthLevel.NotChecked) && keys.Any(k => i.Key.StartsWith(k, StringComparison.Ordinal));
        return items.Select(i =>
        {
            var others = Together.SelectMany(t => In(t.Seen, i) ? items.Where(o => In(t.Behind, o)) : In(t.Behind, i) ? items.Where(o => In(t.Seen, o)) : []).Where(o => !ReferenceEquals(o, i)).Distinct().ToList();
            return others.Count == 0 ? i : i with { Related = others };
        }).ToList();
    }

    /// <summary>The checks a finding says were left out, as in "health.check.&lt;name&gt;"; empty for all others.</summary>
    public static string[] UncheckedOf(HealthItem i) => i.Level != HealthLevel.NotChecked ? []
        : i.Args.Length > 0 && HealthCheck.NamesIn(i.Args[0]) is { Length: > 0 } names ? names
        : i.Key == "ram.channels" ? ["channels"] : i.Key == "disk.logged.unknown" ? ["disklog"]
        : i.Key.Split('.')[0] switch { "temp" => ["cpuheat"], "disk" => ["drives"], "ram" => ["memory"], var other => [other] };
}
