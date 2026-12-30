namespace Volt.Core.Analysis;

/// <param name="MaxUs">Longest time without a break in which this driver had the largest part.</param>
/// <param name="Long">Such times of 500 µs and more.</param>
/// <param name="VeryLong">Such times of 1000 µs and more.</param>
/// <param name="Busy">All of its work as a share of one core: 0.5 = half of it all the time.</param>
public sealed record DriverDelay(string Driver, double MaxUs, long Long, long VeryLong, double Busy = 0);

/// <summary>A moment in which drivers held a processor for a long time.</summary>
public sealed record LongDelay(double AtMs, double LengthUs, string Driver);

/// <summary>What the user has said about the measurement: "now it crackled".</summary>
/// <param name="Said">How often.</param>
/// <param name="Met">In how many of them a driver held a processor shortly before.</param>
/// <param name="Driver">The one that was there most often; "" when none was.</param>
/// <param name="ByDriver">In how many of them it was this one.</param>
/// <param name="Chance">How often it would be there at any other moment, 0 to 1.</param>
public sealed record HeardMoments(int Said, int Met, string Driver, int ByDriver, double Chance)
{
    public static readonly HeardMoments None = new(0, 0, "", 0, 0);
}

/// <param name="Kind">heard, bad, busy, warn, elsewhere, rare or ok.</param>
/// <param name="Culprit">Driver behind it; empty for ok and elsewhere.</param>
public sealed record DriverDelayVerdict(string Kind, string Culprit, double MaxUs, long Times);

/// <summary>
/// Reads the measurement of driver calls. While a driver runs at this level nothing else gets its processor: sound breaks
/// off, the mouse and frames wait. A single long call says little — nearly every PC has one now and then — so a driver is
/// only blamed when long calls come again and again, or when they were there each time the user heard something.
/// </summary>
public static class DriverDelays
{
    public const double LongUs = 500, VeryLongUs = 1000;
    /// <summary>A quarter of a core all the time. Each call may be short; together they are what makes the PC crawl.</summary>
    public const double BusyShare = 0.25;
    /// <summary>Hearing it, finding the key and pressing it.</summary>
    public const double ReactionMs = 3000;

    public static DriverDelayVerdict Judge(IReadOnlyCollection<DriverDelay> drivers, double seconds, HeardMoments? heard = null)
    {
        heard ??= HeardMoments.None;
        // What the user noticed counts more than what was measured, as long as it is not there all the time anyway.
        if (heard.ByDriver >= 2 && heard.ByDriver * 3 >= heard.Said * 2 && heard.Chance <= 0.5 && drivers.FirstOrDefault(d => d.Driver == heard.Driver) is { } h)
            return new("heard", h.Driver, h.MaxUs, heard.ByDriver);
        bool nothingThere = heard.Said >= 2 && heard.Met * 3 < heard.Said;
        // At least three times, and on average every twenty seconds or more often.
        double often = Math.Max(3, seconds / 20);
        if (!nothingThere && drivers.Where(d => d.VeryLong >= often).MaxBy(d => d.VeryLong) is { } bad) return new("bad", bad.Driver, bad.MaxUs, bad.VeryLong);
        if (drivers.Where(d => d.Busy >= BusyShare).MaxBy(d => d.Busy) is { } busy) return new("busy", busy.Driver, busy.MaxUs, busy.Long);
        if (nothingThere) return new("elsewhere", "", drivers.Select(d => d.MaxUs).DefaultIfEmpty(0).Max(), heard.Said);
        if (drivers.Where(d => d.Long >= often).MaxBy(d => d.Long) is { } warn) return new("warn", warn.Driver, warn.MaxUs, warn.Long);
        if (drivers.Where(d => d.VeryLong > 0).MaxBy(d => d.MaxUs) is { } rare) return new("rare", rare.Driver, rare.MaxUs, rare.VeryLong);
        return new("ok", "", drivers.Select(d => d.MaxUs).DefaultIfEmpty(0).Max(), 0);
    }

    /// <summary>Which driver was there in the seconds before each of the moments.</summary>
    public static HeardMoments Match(IReadOnlyList<double> saidMs, IReadOnlyList<LongDelay> delays, double seconds)
    {
        if (saidMs.Count == 0) return HeardMoments.None;
        var before = saidMs.Select(at => delays.Where(d => d.AtMs <= at && d.AtMs + d.LengthUs / 1000 >= at - ReactionMs).Select(d => d.Driver).ToHashSet(StringComparer.OrdinalIgnoreCase)).ToList();
        int met = before.Count(b => b.Count > 0);
        if (met == 0) return new(saidMs.Count, 0, "", 0, 0);
        // Of two that were there equally often, the one that is there less often otherwise says more.
        double Chance(string driver)
        {
            double covered = 0, until = 0;
            foreach (var d in delays.Where(d => d.Driver.Equals(driver, StringComparison.OrdinalIgnoreCase)).OrderBy(d => d.AtMs))
            {
                double from = Math.Max(until, d.AtMs), to = Math.Min(seconds * 1000, d.AtMs + d.LengthUs / 1000 + ReactionMs);
                if (to > from) (covered, until) = (covered + to - from, to);
            }
            return seconds <= 0 ? 1 : Math.Min(1, covered / (seconds * 1000));
        }
        var best = before.SelectMany(b => b).GroupBy(d => d, StringComparer.OrdinalIgnoreCase).Select(g => (Driver: g.Key, Times: g.Count(), Chance: Chance(g.Key))).OrderByDescending(x => x.Times).ThenBy(x => x.Chance).First();
        return new(saidMs.Count, met, best.Driver, best.Times, best.Chance);
    }

    /// <summary>
    /// Parts of Windows that do the work of other drivers. Windows only tells whose routine it called, so a network card shows up as
    /// ndis.sys and a graphics card as dxgkrnl.sys, and people look for a "driver update for ndis.sys" that does not exist.
    /// </summary>
    private static readonly HashSet<string> Carriers = new(StringComparer.OrdinalIgnoreCase)
    {
        "ntoskrnl.exe", "hal.dll", "ndis.sys", "tcpip.sys", "netio.sys", "fwpkclnt.sys", "afd.sys", "dxgkrnl.sys", "dxgmms1.sys", "dxgmms2.sys", "storport.sys", "classpnp.sys", "ataport.sys",
        "wdf01000.sys", "portcls.sys", "ks.sys", "hdaudbus.sys", "usbport.sys", "usbxhci.sys", "ucx01000.sys", "usbccgp.sys", "usbhub3.sys", "hidclass.sys", "hidusb.sys", "bthport.sys", "bthusb.sys",
        "fltmgr.sys", "vmbkmcl.sys", "vmbus.sys", "vmbusr.sys", "win32kbase.sys", "win32kfull.sys", "win32k.sys",
    };

    public static bool IsCarrier(string driver) => Carriers.Contains(driver);

    /// <summary>
    /// Who was working at one look into a call: the innermost driver that is no carrier. Frames beyond the routine itself belong to
    /// whatever was interrupted. The carrier itself when nobody else is there.
    /// </summary>
    /// <param name="modules">Drivers on the stack, innermost first; "" where the address is unknown.</param>
    public static string Worker(IReadOnlyList<string> modules, string routine)
    {
        int last = -1;
        for (int i = 0; i < modules.Count; i++) if (modules[i].Equals(routine, StringComparison.OrdinalIgnoreCase)) last = i;
        for (int i = 0; i <= last; i++) if (modules[i].Length > 0 && !IsCarrier(modules[i])) return modules[i];
        return routine;
    }

    /// <summary>The driver behind a carrier, when enough looks agree; null when that cannot be said.</summary>
    /// <param name="looks">How often each driver was found at work inside its calls, the carrier itself among them.</param>
    public static (string Driver, double Share)? Behind(string carrier, IReadOnlyDictionary<string, int> looks)
    {
        int all = looks.Values.Sum();
        if (all < 5) return null;
        var (driver, times) = looks.MaxBy(l => l.Value);
        return !driver.Equals(carrier, StringComparison.OrdinalIgnoreCase) && times * 2 > all ? (driver, (double)times / all) : null;
    }

    /// <summary>What a driver is for: network, graphics, storage, audio, usb, power, windows or other. Decides the advice.</summary>
    public static string KindOf(string driver)
    {
        string d = driver.ToLowerInvariant();
        if (d.EndsWith(".sys", StringComparison.Ordinal)) d = d[..^4];
        bool Starts(params string[] names) => names.Any(n => d.StartsWith(n, StringComparison.Ordinal));
        switch (KnownDrivers.Of(driver)?.Kind)
        {
            case "wifi" or "lan": return "network";
            case "graphics": return "graphics";
            case "sound": return "audio";
            case "storage": return "storage";
            case "usb" or "bluetooth" or "peripheral": return "usb";
            case "antivirus" or "vpn" or "netfilter" or "anticheat" or "vm" or "tool": return "other"; // not the network card behind which a VPN sits
        }
        if (Starts("nvlddmkm", "amdkmdag", "atikmdag", "igdkmd", "dxgkrnl", "dxgmms", "nvkflt")) return "graphics";
        if (Starts("ndis", "tcpip", "netio", "rt6", "rt8", "rtl", "rtw", "e1", "e2f", "netw", "netad", "bcm", "athw", "athr", "qca", "mtk", "l1c", "l2", "killer", "nwifi", "vwifi", "wfplwf", "afd", "fwpkclnt")) return "network";
        if (Starts("storport", "stornvme", "storahci", "iastor", "amd_sata", "amdsata", "nvme", "disk", "classpnp", "ntfs", "rcraid", "mv9", "ataport")) return "storage";
        if (Starts("hdaud", "portcls", "rtkv", "ks", "usbaudio", "nvhda", "atihd", "amdhda", "vbaudio", "vbaud")) return "audio";
        if (Starts("usb", "ucx", "xhci", "hid", "mou", "kbd", "bth", "xusb", "xinput")) return "usb";
        if (Starts("acpi", "intelppm", "amdppm", "processr", "pci", "amdgpio", "amdpsp")) return "power";
        if (Starts("ntoskrnl", "hal", "wdf01000", "win32k", "fltmgr", "ci")) return "windows";
        return "other";
    }
}
