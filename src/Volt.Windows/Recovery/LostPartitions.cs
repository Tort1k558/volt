using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Volt.Windows.Recovery;

/// <summary>A piece of another source, for example a partition of a disk.</summary>
public sealed class PartSource(IBlockSource disk, long start, long length) : IBlockSource, ICopySource
{
    private ICopySource? Whole => disk as ICopySource;
    bool ICopySource.Closely { get => Whole?.Closely ?? false; set { if (Whole is { } w) w.Closely = value; } }
    IReadOnlyList<(long From, long To)> ICopySource.Dead => Inside(Whole?.Dead);
    IReadOnlyList<(long From, long To)> ICopySource.Skipped => Inside(Whole?.Skipped);
    void ICopySource.Assume(IEnumerable<(long From, long To)> dead) => Whole?.Assume(dead.Select(d => (d.From + start, d.To + start)));
    IReadOnlyList<(long From, long To)> ICopySource.TakeBack() => Inside(Whole?.TakeBack());
    void ICopySource.MakeSure() => Whole?.MakeSure();
    private List<(long From, long To)> Inside(IReadOnlyList<(long From, long To)>? places) =>
        places?.Select(p => (From: Math.Max(0, p.From - start), To: Math.Min(length, p.To - start))).Where(p => p.From < p.To).ToList() ?? [];
    public long Length => length;
    public long BadBytes => disk.BadBytes;
    public Reading How(long offset, long bytes) => disk.How(start + offset, bytes);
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
/// <param name="FileSystem">What was recognised there, "" when nothing was, "BitLocker" when it is encrypted: then nothing can be read there.</param>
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
            long at = from;
            while (to - at >= LeastGap && Beginning(disk, at, to) is { } p)
            {
                found.Add(p);
                at = p.Start + p.Length;
            }
            // Its beginning is gone, but NTFS keeps a second header in its last sector.
            var last = to - at >= LeastGap ? End(disk, at, to) : null;
            // Only its first gigabyte was looked at. A partition further on must not be passed over in silence.
            long rest = (last?.Start ?? to) - at;
            if (rest >= LeastUnknown) found.Add(new(0, at, rest, ""));
            if (last is not null) found.Add(last);
        }
        return found;
    }

    /// <summary>
    /// Windows begins partitions at whole megabytes, on small disks at 64 KB, and memory cards begin at odd sectors. So every
    /// sector of the first megabytes is looked at, and then each whole megabyte: small partitions of Windows itself come first.
    /// </summary>
    private static LostPartition? Beginning(IBlockSource disk, long from, long to)
    {
        var block = new byte[MiB];
        var header = new byte[512];
        for (long at = from, near = Math.Min(to, from + 8 * MiB); at < near; at += MiB)
        {
            disk.Read(at, block);
            for (int k = 0; k + 512 <= block.Length; k += 512)
            {
                if (block[k + 510] != 0x55 || block[k + 511] != 0xAA) continue;
                block.AsSpan(k, 512).CopyTo(header);
                if (Volume(disk, header, at + k, from, to) is { } p) return p;
            }
        }
        for (long at = (from / MiB + 8) * MiB, end = Math.Min(to, from + 1024 * MiB); at < end; at += MiB)
        {
            disk.Read(at, header);
            if (Volume(disk, header, at, from, to) is { } p) return p;
        }
        return null;
    }

    /// <summary>The volume a header belongs to: its own place, or a little before it when the header is a spare one.</summary>
    private static LostPartition? Volume(IBlockSource disk, byte[] header, long at, long from, long to)
    {
        if (LockedVolumeException.Begins(header))
        {
            if (at % (64 << 10) != 0) return null;
            // Its header does not always tell the size; then it is taken to reach to the end of the free room.
            long size = BinaryPrimitives.ReadInt64LittleEndian(header.AsSpan(40)) is > 0 and < 1L << 41 and var sectors ? sectors * BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(11)) : 0;
            return new(0, at, size >= 16 * MiB && at + size <= to + MiB ? Math.Min(size, to - at) : to - at, "BitLocker");
        }
        if (Described(header) is not { } d || d.Length < 16 * MiB) return null;
        int sector = d.FileSystem == "exFAT" ? 1 << header[108] : BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(11));
        // Every header tells where its partition begins on the disk.
        long told = d.FileSystem == "exFAT" ? BinaryPrimitives.ReadInt64LittleEndian(header.AsSpan(64)) : BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(28));
        told = told is > 0 and < 1L << 50 ? told * sector : -1;
        bool spare = told >= from && (at - told == 6 * sector || at - told == 12 * sector);
        if (!spare && told != at && at % (64 << 10) != 0) return null; // left from something else
        long start = spare ? told : at;
        if (start + d.Length > to + MiB) return null;
        var part = new PartSource(disk, start, Math.Min(d.Length, to - start));
        try
        {
            // The tables must be there as well.
            if (spare) { if (DamagedVolume.BySpareHeader(part) is null) return null; }
            else LostVolume.Open(part);
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or OverflowException or ArgumentException) { return null; }
        return new(0, start, part.Length, d.FileSystem);
    }

    /// <summary>Partitions among places that look like their headers, in the order of the disk. What lies inside of one that was accepted, for example the disk of a virtual PC, belongs to it.</summary>
    /// <param name="from">Where the searched room begins on <paramref name="disk"/>; the places count from there.</param>
    internal static List<LostPartition> Among(IBlockSource disk, IEnumerable<long> places, long from, long to)
    {
        var found = new List<LostPartition>();
        var header = new byte[512];
        foreach (long at in places.Order().Select(p => from + p))
        {
            if (found.Count > 0 && at < found[^1].Start + found[^1].Length) continue;
            disk.Read(at, header);
            if (Volume(disk, header, at, from, to) is { } p) { found.Add(p); continue; }
            // The spare header of NTFS stands in the last sector.
            if (Described(header) is not { FileSystem: "NTFS" } d) continue;
            long start = at + BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(11)) - d.Length;
            if (start >= from && (found.Count == 0 || start >= found[^1].Start + found[^1].Length) && DamagedVolume.BySpareHeader(new PartSource(disk, start, d.Length)) is not null) found.Add(new(0, start, d.Length, d.FileSystem));
        }
        return found;
    }

    private static LostPartition? End(IBlockSource disk, long from, long to)
    {
        var block = new byte[MiB];
        var header = new byte[512];
        for (long at = Math.Max(from, to - MiB), last = Math.Max(from, to - 8 * MiB); ; at = Math.Max(last, at - MiB))
        {
            disk.Read(at, block);
            for (int k = block.Length - 512; k >= 0; k -= 512)
            {
                if (at + k + 512 > to || block[k + 510] != 0x55 || block[k + 511] != 0xAA) continue;
                block.AsSpan(k, 512).CopyTo(header);
                if (Described(header) is not { FileSystem: "NTFS" } d) continue;
                long start = at + k + BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(11)) - d.Length;
                if (start < from || DamagedVolume.BySpareHeader(new PartSource(disk, start, d.Length)) is null) continue;
                return new(0, start, d.Length, d.FileSystem);
            }
            if (at <= last) return null;
        }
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
    internal static bool Covers(LostPartition part, string folder)
    {
        string mount = FileRecovery.Mount(folder);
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