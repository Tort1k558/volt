using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Volt.Windows.Recovery;

/// <summary>A piece of another source, for example a partition of a disk.</summary>
public sealed class PartSource(IBlockSource disk, long start, long length) : IBlockSource
{
    public long Length => length;
    public long BadBytes => disk.BadBytes;
    public void Read(long offset, Span<byte> buffer)
    {
        int n = offset < 0 || offset >= length ? 0 : (int)Math.Min(buffer.Length, length - offset);
        if (n > 0) disk.Read(start + offset, buffer[..n]);
        buffer[n..].Clear();
    }
    /// <summary>The disk belongs to whoever has opened it.</summary>
    public void Dispose() { }
}

/// <summary>
/// Room on a disk that no partition covers. After a partition was deleted, or the table of partitions got lost, the files are
/// usually all there, but Windows shows neither a letter nor a folder.
/// </summary>
/// <param name="FileSystem">What was recognised there, "" when nothing was.</param>
public sealed record LostPartition(int Disk, long Start, long Length, string FileSystem)
{
    private const string Prefix = @"\\.\PhysicalDrive";
    /// <summary>What <see cref="FileRecovery"/> takes instead of a drive.</summary>
    public string Address => string.Create(CultureInfo.InvariantCulture, $"{Prefix}{Disk}|{Start}|{Length}");
    internal string Device => Prefix + Disk.ToString(CultureInfo.InvariantCulture);

    public static LostPartition? Parse(string address)
    {
        if (!address.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) return null;
        var p = address[Prefix.Length..].Split('|');
        return p.Length == 3 && int.TryParse(p[0], NumberStyles.None, CultureInfo.InvariantCulture, out int disk) && long.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out long start)
            && long.TryParse(p[2], NumberStyles.None, CultureInfo.InvariantCulture, out long length) && length > 0 ? new(disk, start, length, "") : null;
    }
}

public static unsafe class LostPartitions
{
    private const long MiB = 1 << 20;
    /// <summary>Smaller gaps are left by the way partitions are laid out.</summary>
    internal const long LeastGap = 64 * MiB, LeastUnknown = 1024 * MiB;

    /// <summary>Lost partitions of a disk; reading only. Needs administrator rights. Empty when the disk cannot be asked.</summary>
    public static List<LostPartition> Find(int disk)
    {
        try
        {
            using var source = new VolumeSource(new LostPartition(disk, 0, 1, "").Device);
            if (Layout(disk) is not { } used) return [];
            return Find(source, Gaps(source.Length, used)).Select(p => p with { Disk = disk }).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    internal static List<(long From, long To)> Gaps(long size, IEnumerable<(long Start, long Length)> used)
    {
        var gaps = new List<(long, long)>();
        long at = 0;
        foreach (var (start, length) in used.Where(p => p.Length > 0).OrderBy(p => p.Start))
        {
            if (start - at >= LeastGap) gaps.Add((at, start));
            at = Math.Max(at, start + length);
        }
        if (size - at >= LeastGap) gaps.Add((at, size));
        return gaps;
    }

    internal static List<LostPartition> Find(IBlockSource disk, IEnumerable<(long From, long To)> gaps)
    {
        var found = new List<LostPartition>();
        foreach (var (from, to) in gaps)
        {
            int before = found.Count;
            for (long at = from; to - at >= LeastGap;)
            {
                if (Beginning(disk, at, to) is not { } p) break;
                found.Add(p);
                at = p.Start + p.Length;
            }
            // Its beginning is gone, but NTFS keeps a second header in its last sector.
            if (found.Count == before && End(disk, from, to) is { } last) found.Add(last);
            if (found.Count == before && to - from >= LeastUnknown) found.Add(new(0, from, to - from, ""));
        }
        return found;
    }

    /// <summary>Windows begins partitions at whole megabytes, older systems at sector 63. Small ones of Windows itself come first.</summary>
    private static LostPartition? Beginning(IBlockSource disk, long from, long to)
    {
        var places = new List<long> { from };
        if (from == 0) places.Add(63 * 512);
        for (long at = (from / MiB + 1) * MiB, end = Math.Min(to, from + 1024 * MiB); at < end; at += MiB) places.Add(at);
        var header = new byte[512];
        foreach (long at in places)
        {
            disk.Read(at, header);
            if (Described(header) is not { } d || d.Length < 16 * MiB || at + d.Length > to + MiB) continue;
            long length = Math.Min(d.Length, to - at);
            try { LostVolume.Open(new PartSource(disk, at, length)); } // the tables must be there as well
            catch (Exception ex) when (ex is IOException or NotSupportedException or OverflowException or ArgumentException) { continue; }
            return new(0, at, length, d.FileSystem);
        }
        return null;
    }

    private static LostPartition? End(IBlockSource disk, long from, long to)
    {
        var header = new byte[512];
        for (long edge = to / MiB * MiB, k = 0; k < 4; k++, edge -= MiB)
            foreach (int sector in new[] { 512, 4096 })
            {
                if (edge - sector < from) continue;
                disk.Read(edge - sector, header);
                if (Described(header) is not { FileSystem: "NTFS" } d || edge - d.Length < from) continue;
                if (DamagedVolume.BySpareHeader(new PartSource(disk, edge - d.Length, d.Length)) is null) continue;
                return new(0, edge - d.Length, d.Length, d.FileSystem);
            }
        return null;
    }

    /// <summary>File system and size as its first sector tells them.</summary>
    internal static (string FileSystem, long Length)? Described(byte[] b)
    {
        if (b[510] != 0x55 || b[511] != 0xAA) return null;
        int sector = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(11));
        switch (Encoding.ASCII.GetString(b, 3, 8))
        {
            case "NTFS    ":
                long sectors = BinaryPrimitives.ReadInt64LittleEndian(b.AsSpan(40));
                return sector is 512 or 1024 or 2048 or 4096 && sectors is > 0 and < 1L << 50 ? ("NTFS", (sectors + 1) * sector) : null; // and the spare header
            case "EXFAT   ":
                long size = BinaryPrimitives.ReadInt64LittleEndian(b.AsSpan(72));
                return b[108] is >= 9 and <= 12 && size is > 0 and < 1L << 50 ? ("exFAT", size << b[108]) : null;
            default:
                if (!FatVolume.Looks(b)) return null;
                long all = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(19));
                if (all == 0) all = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(32));
                return all > 0 ? (BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(22)) == 0 ? "FAT32" : "FAT", all * sector) : null;
        }
    }

    /// <summary>Partitions Windows knows of. Null when it does not tell.</summary>
    private static List<(long Start, long Length)>? Layout(int disk)
    {
        using var handle = CreateFile(new LostPartition(disk, 0, 1, "").Device, 0x80000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (handle.IsInvalid) return null;
        var data = new byte[48 + 144 * 256];
        fixed (byte* p = data)
            if (!DeviceIoControl(handle, 0x00070050, null, 0, p, (uint)data.Length, out _, IntPtr.Zero)) return null;
        var list = new List<(long, long)>();
        int style = BinaryPrimitives.ReadInt32LittleEndian(data), count = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4));
        for (int i = 0; i < count && style is 0 or 1 && i < 256; i++)
        {
            var e = data.AsSpan(48 + 144 * i, 144);
            // The container of logical drives (MBR) covers the free room between them as well.
            if (style == 0 && e[32] is 0 or 0x05 or 0x0F) continue;
            list.Add((BinaryPrimitives.ReadInt64LittleEndian(e[8..]), BinaryPrimitives.ReadInt64LittleEndian(e[16..])));
        }
        return list;
    }

    /// <summary>Whether a folder lies on this very piece of the disk, for example because a new partition was made there.</summary>
    internal static bool Covers(LostPartition part, string mount)
    {
        var name = new StringBuilder(64);
        if (!GetVolumeNameForVolumeMountPoint(mount, name, name.Capacity)) return false; // on another PC
        using var handle = CreateFile(name.ToString().TrimEnd('\\'), 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        var data = new byte[8 + 24 * 32];
        fixed (byte* p = data)
            if (handle.IsInvalid || !DeviceIoControl(handle, 0x00560000, null, 0, p, (uint)data.Length, out _, IntPtr.Zero)) return false;
        for (int i = 0, n = Math.Min(32, BinaryPrimitives.ReadInt32LittleEndian(data)); i < n; i++)
        {
            var e = data.AsSpan(8 + 24 * i, 24);
            long start = BinaryPrimitives.ReadInt64LittleEndian(e[8..]), end = start + BinaryPrimitives.ReadInt64LittleEndian(e[16..]);
            if (BinaryPrimitives.ReadInt32LittleEndian(e) == part.Disk && start < part.Start + part.Length && end > part.Start) return true;
        }
        return false;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, void* input, uint inputSize, void* output, uint outputSize, out uint returned, IntPtr overlapped);
    [DllImport("kernel32.dll", EntryPoint = "GetVolumeNameForVolumeMountPointW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetVolumeNameForVolumeMountPoint(string mount, StringBuilder name, int length);
}