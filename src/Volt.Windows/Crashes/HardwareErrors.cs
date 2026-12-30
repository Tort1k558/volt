using System.Buffers.Binary;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;

namespace Volt.Windows.Crashes;

/// <summary>A device on the PCI Express bus as an error record names it.</summary>
/// <param name="Port">A port or switch: the error happened on the connection to what hangs on it.</param>
public sealed record PciPlace(int Vendor, int Device, int Bus, int Slot, int Function, bool Port);

/// <summary>One hardware error that Windows was told of (WHEA).</summary>
/// <param name="Fatal">False: corrected by the hardware itself, nothing was lost.</param>
/// <param name="Kind">
/// Who reported it: "pcie", "memory", "cache" (cache of a processor core), "core" (inside of a core), "bus" (the way between the
/// processor, the memory and the devices), "cpu" (the processor, without saying more) or "" when the record does not tell.
/// </param>
/// <param name="Apic">Number of the processor thread (APIC ID), or -1.</param>
public sealed record HardwareError(DateTime TimeUtc, bool Fatal, string Kind, PciPlace? Place = null, int Apic = -1);

public sealed record HardwareErrorGroup(string Kind, bool Fatal, PciPlace? Place, int Count, DateTime LastUtc, IReadOnlyList<int> Apics);

/// <summary>
/// Reads who reported a hardware error. "WHEA_UNCORRECTABLE_ERROR" sounds like the processor, but a graphics card, a drive or a Wi-Fi
/// card whose PCI Express connection breaks ends in the same blue screen. The record says which it was.
/// </summary>
public static class HardwareErrors
{
    /// <summary>A bad contact writes thousands a day. More are not read; the page says "or more" then.</summary>
    public const int Most = 5000;

    private static readonly Guid PcieSection = new("d995e954-bbc1-430f-ad91-b44dcb3c6f35"), MemorySection = new("a5bc1114-6f64-4ede-b863-3e83ed7c83b1"),
        ProcessorSection = new("8a1e1d01-42f9-4557-9c33-565e5cc3f7e8");

    /// <summary>
    /// Meaning of the status of a machine check bank. The lower 16 bits are the same for Intel and AMD. Bit 12 only tells that
    /// corrected errors are being filtered.
    /// </summary>
    internal static string KindOf(ulong status) => (int)(status & 0xEFFF) switch
    {
        >= 0x0C and <= 0x1F => "cache", // caches in general and the tables of addresses (TLB)
        >= 0x80 and <= 0xFF => "memory",
        >= 0x100 and <= 0x1FF => "cache",
        >= 0x800 and <= 0xFFF => "bus",
        >= 0x02 and <= 0x06 or >= 0x400 and <= 0x7FF => "core",
        _ => "cpu",
    };

    /// <summary>The error record of the UEFI standard ("CPER"), as it stands in dumps and in events. Null when it is none.</summary>
    internal static HardwareError? ParseRecord(ReadOnlySpan<byte> b, DateTime timeUtc)
    {
        const int header = 128, descriptor = 72;
        if (b.Length < header || !b[..4].SequenceEqual("CPER"u8)) return null;
        int sections = Math.Min(BinaryPrimitives.ReadUInt16LittleEndian(b[10..]), (ushort)32);
        bool fatal = BinaryPrimitives.ReadUInt32LittleEndian(b[12..]) is 0 or 1; // 2 = corrected, 3 = for information
        HardwareError? found = null;
        for (int i = 0; i < sections; i++)
        {
            int at = header + i * descriptor;
            if (at + descriptor > b.Length) break;
            uint offset = BinaryPrimitives.ReadUInt32LittleEndian(b[at..]);
            if (offset >= b.Length) continue;
            var s = b[(int)offset..];
            var kind = new Guid(b.Slice(at + 16, 16));
            if (kind == PcieSection && s.Length >= 40)
            {
                bool named = (s[0] & 8) != 0;
                int port = BinaryPrimitives.ReadInt32LittleEndian(s[8..]);
                var place = named ? new PciPlace(BinaryPrimitives.ReadUInt16LittleEndian(s[24..]), BinaryPrimitives.ReadUInt16LittleEndian(s[26..]), s[35], s[32], s[31], IsPort(port)) : null;
                // Every bridge on the way may have a section of its own; the device at the end says the most.
                if (found is not { Kind: "pcie", Place: not null } || found.Place.Port && place is { Port: false }) found = new(timeUtc, fatal, "pcie", place);
            }
            else if (kind == MemorySection) found ??= new(timeUtc, fatal, "memory");
            else if (kind == ProcessorSection && s.Length >= 48)
                found ??= new(timeUtc, fatal, KindOf(BinaryPrimitives.ReadUInt64LittleEndian(s[40..])), null, BinaryPrimitives.ReadInt32LittleEndian(s[16..]));
        }
        return found ?? new(timeUtc, fatal, "");
    }

    /// <summary>0 and 1 are devices; root ports, switches and bridges have the numbers behind them.</summary>
    private static bool IsPort(long type) => type is >= 4 and <= 8;

    /// <summary>
    /// The parameters of the blue screen tell the kind even without a dump: the first one is the source, and for a machine check
    /// the third and fourth are the two halves of its status.
    /// </summary>
    internal static HardwareError? FromStop(CrashInfo c)
    {
        if (c.BugCheck != 0x124 || c.Parameters is not [var source, _, var high, var low]) return null;
        return new(c.TimeUtc, true, source switch { 0 or 1 => KindOf((high & 0xFFFFFFFF) << 32 | low & 0xFFFFFFFF), 4 => "pcie", _ => "" });
    }

    /// <summary>An event of WHEA-Logger. Its layout is that of the provider's manifest in Windows 10 and 11. Null: nothing went wrong.</summary>
    internal static HardwareError? FromEvent(int id, int version, IReadOnlyList<object?> values, DateTime timeUtc)
    {
        if (id is not (1 or 2 or >= 16 and <= 27 or >= 40 and <= 49)) return null;
        bool fatal = id == 1 || id >= 16 && id % 2 == 0;
        long Number(int i)
        {
            if (i >= values.Count) return 0;
            return values[i] switch { ulong u => unchecked((long)u), IConvertible c and not string => c.ToInt64(CultureInfo.InvariantCulture), _ => 0 };
        }
        switch (id)
        {
            case 1 or 2:
                return values.OfType<byte[]>().Select(b => ParseRecord(b, timeUtc)).FirstOrDefault(r => r is not null) is { } e ? e with { Fatal = fatal } : new(timeUtc, fatal, "");
            case 16 or 17 or 40 or 41:
                // The second version names the device behind the port too, which moves the numbers by one.
                int vendor = version >= 1 ? 15 : 14;
                return new(timeUtc, fatal, "pcie", Number(vendor) is > 0 and < 0xFFFF and var v ? new((int)v, (int)Number(vendor + 1), (int)Number(8), (int)Number(9), (int)Number(10), IsPort(Number(4))) : null);
            case >= 18 and <= 21:
                return new(timeUtc, fatal, KindOf(unchecked((ulong)Number(3))), null, (int)Number(1));
            case 22 or 23 or >= 46:
                return new(timeUtc, fatal, "memory");
            default:
                return new(timeUtc, fatal, "pcie"); // the older PCI bus
        }
    }

    /// <summary>Hardware errors in the log of Windows, newest first (no rights needed).</summary>
    public static List<HardwareError> Read(int days = 30)
    {
        var list = new List<HardwareError>();
        try
        {
            string query = $"*[System[Provider[@Name='Microsoft-Windows-WHEA-Logger'] and TimeCreated[timediff(@SystemTime) <= {days * 86_400_000L}]]]";
            using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName, query) { ReverseDirection = true });
            while (list.Count < Most && reader.ReadEvent() is { } record)
                using (record)
                    if (record.TimeCreated is { } time && FromEvent(record.Id, record.Version ?? 0, [.. record.Properties.Select(p => (object?)p.Value)], time.ToUniversalTime()) is { } e) list.Add(e);
        }
        catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException) { /* the page says that the log cannot be read */ }
        return list;
    }

    /// <summary>Windows files the record of a fatal error with the next start, as it does the blue screen. It names the device when the parameters cannot.</summary>
    internal static void Attach(IEnumerable<CrashInfo> crashes, IReadOnlyList<HardwareError> errors)
    {
        foreach (var c in crashes.Where(Unnamed))
            if (errors.Where(e => e.Fatal && e.Kind.Length > 0 && (c.Hardware!.Kind.Length == 0 || e.Kind == c.Hardware.Kind) && (e.TimeUtc - c.TimeUtc).Duration() < TimeSpan.FromMinutes(10))
                    .OrderByDescending(e => e.Place is not null).ThenBy(e => (e.TimeUtc - c.TimeUtc).Duration()).FirstOrDefault() is { } found) c.Hardware = found;
    }

    internal static bool Unnamed(CrashInfo c) => c.Hardware is { Kind: "" } or { Kind: "pcie", Place: null };

    public static List<HardwareErrorGroup> Group(IEnumerable<HardwareError> errors) =>
        errors.GroupBy(e => (e.Kind, e.Fatal, e.Place)).Select(g => new HardwareErrorGroup(g.Key.Kind, g.Key.Fatal, g.Key.Place, g.Count(), g.Max(e => e.TimeUtc), [.. g.Select(e => e.Apic).Where(a => a >= 0).Distinct().Order()]))
            .OrderByDescending(g => g.Fatal).ThenByDescending(g => g.Count).ToList();
}
