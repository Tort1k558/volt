using System.Buffers;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Volt.Windows.Recovery;

namespace Volt.Windows.Inventory;

/// <summary>
/// Is a drive forged that already has files on it? A forged one keeps the names and loses the content of everything beyond its real
/// size. So the beginnings of files are read and compared with the place where they lie. Nothing is written.
/// </summary>
public static unsafe class FilesInPlace
{
    internal enum Found { Good, Wrong, Blank }
    internal readonly record struct Seen(long Place, Found What);

    private const int Block = 4096, Enough = 20, MostFiles = 6000;

    /// <returns>Null when there are too few files whose beginning is known.</returns>
    public static CapacityResult? Look(string root, long claimed, Action<double>? progress = null, CancellationToken token = default, TimeSpan? limit = null)
    {
        var clock = Stopwatch.StartNew();
        var longest = limit ?? TimeSpan.FromSeconds(90);
        // First where they lie: that is in the tables and quickly read. Then a choice of them all over the drive.
        var files = new List<(string Path, long Place)>();
        GetDiskFreeSpaceW(root, out uint sectors, out uint sector, out _, out _);
        long cluster = Math.Max(512, (long)sectors * sector);
        foreach (string path in Directory.EnumerateFiles(root, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
        {
            token.ThrowIfCancellationRequested();
            if (clock.Elapsed > longest / 2 || files.Count >= 200_000) break;
            if (FileCheck.Knows(LostFile.ExtensionOf(path)) && Place(path, cluster) is { } place) files.Add((path, place));
        }
        files.Sort((a, b) => a.Place.CompareTo(b.Place));
        var chosen = files.Count <= MostFiles ? files : [.. Enumerable.Range(0, MostFiles).Select(i => files[(int)((long)i * (files.Count - 1) / (MostFiles - 1))])];
        var seen = new List<Seen>();
        byte* memory = (byte*)NativeMemory.AlignedAlloc(Block, Block);
        try
        {
            // From both ends in turn, so that running out of time leaves no part of the drive unseen.
            for (int i = 0; i < chosen.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                if (clock.Elapsed > longest) break;
                var (path, place) = chosen[i % 2 == 0 ? i / 2 : chosen.Count - 1 - i / 2];
                if (Read(path, memory) is int n and >= 512 && Judge(LostFile.ExtensionOf(path), new(memory, n)) is { } what) seen.Add(new(place, what));
                progress?.Invoke((double)i / chosen.Count);
            }
        }
        finally { NativeMemory.AlignedFree(memory); }
        if (!new DriveInfo(root).IsReady) throw new DriveLostException(); // half of the files says little, and less about the other half
        return Conclude(seen, claimed);
    }

    /// <summary>Null when it says nothing: a ".ts" may be a film or the source of a program.</summary>
    internal static Found? Judge(string extension, ReadOnlySpan<byte> head)
    {
        if (!head.ContainsAnyExcept((byte)0) || !head.ContainsAnyExcept((byte)0xFF)) return Found.Blank;
        return FileCheck.HeaderFits(extension, head) switch
        {
            true => Found.Good,
            false when !head.ContainsAnyInRange((byte)0, (byte)8) => null, // text under another name
            false => Found.Wrong,
            _ => null,
        };
    }

    internal static CapacityResult? Conclude(List<Seen> seen, long claimed)
    {
        if (seen.Count < Enough) return null;
        seen.Sort((a, b) => a.Place.CompareTo(b.Place));
        int bad = seen.Count(s => s.What != Found.Good), blank = seen.Count(s => s.What == Found.Blank);
        // The place that parts them best: intact before, spoiled behind.
        int goodBefore = 0, badBefore = 0, best = -1, cut = 0;
        for (int i = 0; i <= seen.Count; i++)
        {
            int score = goodBefore + (bad - badBefore);
            if (score > best) (best, cut) = (score, i);
            if (i < seen.Count) { if (seen[i].What == Found.Good) goodBefore++; else badBefore++; }
        }
        int behind = seen.Count - cut, badBehind = seen.Skip(cut).Count(s => s.What != Found.Good), badFront = bad - badBehind;
        if (cut > 0 && badBehind >= 5 && badBehind >= behind * 0.8 && badFront <= cut * 0.1)
            return new(claimed, seen[cut].Place, behind, badBehind, "seen-forged");
        // Single files with a strange beginning are found on every drive; empty ones are not.
        if (blank >= 3 && blank >= seen.Count * 0.02) return new(claimed, 0, seen.Count, blank, "seen-broken");
        // Most of them spoiled, and not from one place on: scrambled by a program, for example. That tells nothing about the size.
        if (bad * 2 > seen.Count) return null;
        return new(claimed, seen.Last(s => s.What == Found.Good).Place, seen.Count, 0, "seen-ok");
    }

    /// <summary>Where on the drive a file begins. Null for tiny ones that lie in the table itself, and for holes.</summary>
    private static long? Place(string path, long cluster)
    {
        const uint attributes = 0x80, pointers = 0x00090073;
        using var file = CreateFileW(Long(path), attributes, 7, IntPtr.Zero, 3, 0x00200000, IntPtr.Zero);
        if (file.IsInvalid) return null;
        long from = 0;
        var o = stackalloc long[4]; // number of pieces, first cluster of the file, first piece: end in the file and place on the drive
        DeviceIoControl(file, pointers, &from, 8, o, 32, out uint got, IntPtr.Zero);
        return got >= 32 && *(uint*)o > 0 && o[3] >= 0 ? o[3] * cluster : null;
    }

    /// <summary>Past the memory of Windows: what was copied a moment ago would still look fine there.</summary>
    private static int Read(string path, byte* memory)
    {
        const uint read = 0x80000000, unbuffered = 0x20000000;
        using var file = CreateFileW(Long(path), read, 7, IntPtr.Zero, 3, unbuffered, IntPtr.Zero);
        return !file.IsInvalid && ReadFile(file, memory, Block, out uint n, IntPtr.Zero) ? (int)n : 0;
    }

    private static string Long(string path) => path.StartsWith(@"\\", StringComparison.Ordinal) ? path : @"\\?\" + path;
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ReadFile(SafeFileHandle file, byte* buffer, uint size, out uint read, IntPtr overlapped);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeviceIoControl(SafeFileHandle device, uint code, void* input, uint inputSize, void* output, uint outputSize, out uint returned, IntPtr overlapped);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetDiskFreeSpaceW(string root, out uint sectorsPerCluster, out uint bytesPerSector, out uint free, out uint total);
}
