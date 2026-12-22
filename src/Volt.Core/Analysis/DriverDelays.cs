namespace Volt.Core.Analysis;

/// <param name="Long">Calls of 500 µs and more.</param>
/// <param name="VeryLong">Calls of 1000 µs and more.</param>
public sealed record DriverDelay(string Driver, double MaxUs, long Long, long VeryLong);

/// <param name="Kind">ok, rare, warn or bad.</param>
/// <param name="Culprit">Driver behind it; empty for ok.</param>
public sealed record DriverDelayVerdict(string Kind, string Culprit, double MaxUs, long Times);

/// <summary>
/// Reads the measurement of driver calls. While a driver runs at this level nothing else gets its processor: sound breaks
/// off, the mouse and frames wait. A single long call says little — nearly every PC has one now and then — so a driver is
/// only blamed when long calls come again and again.
/// </summary>
public static class DriverDelays
{
    public const double LongUs = 500, VeryLongUs = 1000;

    public static DriverDelayVerdict Judge(IReadOnlyCollection<DriverDelay> drivers, double seconds)
    {
        // At least three times, and on average every twenty seconds or more often.
        double often = Math.Max(3, seconds / 20);
        if (drivers.Where(d => d.VeryLong >= often).MaxBy(d => d.VeryLong) is { } bad) return new("bad", bad.Driver, bad.MaxUs, bad.VeryLong);
        if (drivers.Where(d => d.Long >= often).MaxBy(d => d.Long) is { } warn) return new("warn", warn.Driver, warn.MaxUs, warn.Long);
        if (drivers.Where(d => d.VeryLong > 0).MaxBy(d => d.MaxUs) is { } rare) return new("rare", rare.Driver, rare.MaxUs, rare.VeryLong);
        return new("ok", "", drivers.Select(d => d.MaxUs).DefaultIfEmpty(0).Max(), 0);
    }

    /// <summary>What a driver is for: network, graphics, storage, audio, usb, power, windows or other. Decides the advice.</summary>
    public static string KindOf(string driver)
    {
        string d = driver.ToLowerInvariant();
        if (d.EndsWith(".sys", StringComparison.Ordinal)) d = d[..^4];
        bool Starts(params string[] names) => names.Any(n => d.StartsWith(n, StringComparison.Ordinal));
        if (Starts("nvlddmkm", "amdkmdag", "atikmdag", "igdkmd", "dxgkrnl", "dxgmms", "nvkflt")) return "graphics";
        if (Starts("ndis", "tcpip", "netio", "rt6", "rt8", "rtl", "rtw", "e1", "e2f", "netw", "netad", "bcm", "athw", "athr", "qca", "mtk", "l1c", "l2", "killer", "nwifi", "vwifi", "wfplwf", "afd")) return "network";
        if (Starts("storport", "stornvme", "storahci", "iastor", "amd_sata", "amdsata", "nvme", "disk", "classpnp", "ntfs", "rcraid", "mv9")) return "storage";
        if (Starts("hdaud", "portcls", "rtkv", "ks", "usbaudio", "nvhda", "atihd", "amdhda", "vbaudio", "vbaud")) return "audio";
        if (Starts("usb", "ucx", "xhci", "hid", "mou", "kbd", "bth", "xusb", "xinput")) return "usb";
        if (Starts("acpi", "intelppm", "amdppm", "processr", "pci", "amdgpio", "amdpsp")) return "power";
        if (Starts("ntoskrnl", "hal", "wdf01000", "win32k", "fltmgr", "ci")) return "windows";
        return "other";
    }
}
