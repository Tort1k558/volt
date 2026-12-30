using System.Buffers.Binary;
using System.Globalization;

namespace Volt.Windows.Inventory;

/// <summary>Resting: the generation is low while nothing is read, which many PCs do to save power. That proves no limit.</summary>
public enum LinkState { Full, Slower, MuchSlower, Resting }

/// <summary>How a drive is connected and what it could do itself, for example "PCIe 3.0 ×4" and "PCIe 4.0 ×4".</summary>
public sealed record DriveLink(string Now, string Can, LinkState State, bool Sata = false);

/// <summary>Whether a drive sits in a slot or at a port that is slower than the drive. Nothing is written and nothing is measured.</summary>
public static class DriveLinks
{
    public static DriveLink? Read(DiskDetail d, string? pnpId) => d switch
    {
        { Interface: "NVMe" } when pnpId is not null => PciLink.OfDrive(pnpId) is { } link ? Of(link, d.Model) : null,
        // A hard disk is slower than the oldest SATA, so its port does not matter.
        { Interface: "SATA" or "ATA", MediaType: "SSD", DiskNumber: >= 0 } => OfIdentity(SataWear.Identity(d.DiskNumber)),
        _ => null,
    };

    /// <summary>
    /// Can do either 4.0 ×4 or 5.0 ×2, which is equally fast, but reports the best of both together, 5.0 ×4
    /// (github.com/hiyohiyo/CrystalDiskInfo/issues/320).
    /// </summary>
    private static bool TwoWays(string model) => model.Contains("990 EVO", StringComparison.OrdinalIgnoreCase);

    public static DriveLink? Of(PciLinkInfo l, string model)
    {
        if (l.CurrentSpeed is < 1 or > 6 || l.MaxSpeed is < 1 or > 6 || l.CurrentWidth < 1 || l.MaxWidth < 1) return null;
        static string Name(int speed, int width) => $"{PciLinkInfo.Generation(speed)} ×{width}";
        string now = Name(l.CurrentSpeed, l.CurrentWidth), can = Name(l.MaxSpeed, l.MaxWidth);
        if (l.CurrentSpeed >= l.MaxSpeed && l.CurrentWidth >= l.MaxWidth) return new(now, now, LinkState.Full);
        if (TwoWays(model) && l is { MaxSpeed: 5, MaxWidth: 4 })
        {
            if (l is { CurrentSpeed: 5, CurrentWidth: 2 } or { CurrentSpeed: 4, CurrentWidth: 4 }) return new(now, now, LinkState.Full);
            can = Name(4, 4);
        }
        // The generation changes with the load, the number of lanes does not.
        var state = l.CurrentWidth * 4 <= l.MaxWidth ? LinkState.MuchSlower
            : l.CurrentWidth >= l.MaxWidth && l.CurrentSpeed <= 2 && l.MaxSpeed >= 3 ? LinkState.Resting : LinkState.Slower;
        return new(now, can, state);
    }

    /// <summary>
    /// Words 76 and 77 of what a SATA drive tells about itself (IDENTIFY DEVICE): the speeds it knows, one bit each, and the number of
    /// the one in use. Older drives leave the second one empty.
    /// </summary>
    internal static DriveLink? OfIdentity(ReadOnlySpan<byte> identity)
    {
        if (identity.Length < 512) return null;
        int known = BinaryPrimitives.ReadUInt16LittleEndian(identity[152..]), now = BinaryPrimitives.ReadUInt16LittleEndian(identity[154..]);
        if (known is 0 or 0xFFFF || now is 0 or 0xFFFF || (known & 1) != 0) return null;
        int best = (known & 8) != 0 ? 3 : (known & 4) != 0 ? 2 : (known & 2) != 0 ? 1 : 0;
        now = (now >> 1) & 7;
        if (best == 0 || now == 0 || now > best) return null;
        static string Name(int generation) => $"SATA {(1.5 * (1 << (generation - 1))).ToString("0.#", CultureInfo.InvariantCulture)} Gbit/s";
        return new(Name(now), Name(best), now == best ? LinkState.Full : best - now >= 2 ? LinkState.MuchSlower : LinkState.Slower, Sata: true);
    }
}
