using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Volt.Windows.Inventory;

/// <param name="Name">Null for small files, whose names nobody needs.</param>
/// <param name="Allocated">Space on the drive; the length for file systems that do not tell it.</param>
/// <param name="Id">Number of the file on its volume, the same for all names of a file; 0 when unknown.</param>
internal readonly record struct FolderEntry(string? Name, bool Folder, bool Link, long Length, long Allocated, long Id, long Activity);

/// <summary>
/// Lists a folder with the space every file really takes and with file numbers. Windows delivers both together with the
/// names, so no file has to be opened.
/// </summary>
internal static unsafe class FolderReader
{
    private const int BufferBytes = 64 << 10, NameAt = 104;
    [ThreadStatic] private static byte[]? _buffer;

    /// <exception cref="UnauthorizedAccessException">The folder may not be read.</exception>
    /// <exception cref="IOException">Another error of Windows.</exception>
    public static List<FolderEntry> Read(string path)
    {
        string full = path.Length < 248 ? path : @"\\?\" + path;
        using var handle = CreateFile(full, 1, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero);
        if (handle.IsInvalid) throw Error(Marshal.GetLastWin32Error(), path);
        var list = new List<FolderEntry>();
        var buffer = _buffer ??= new byte[BufferBytes];
        fixed (byte* data = buffer)
            for (int kind = 11; ; kind = 10) // 11 = from the beginning, 10 = continue
            {
                if (!GetFileInformationByHandleEx(handle, kind, data, BufferBytes))
                {
                    int error = Marshal.GetLastWin32Error();
                    if (error == 18) return list; // no more files
                    if (kind == 11 && error is 1 or 50 or 87 or 124) return Plain(path); // the file system does not know this question
                    throw Error(error, path);
                }
                for (int at = 0; ;)
                {
                    var e = buffer.AsSpan(at);
                    Add(list, e, full);
                    int next = BinaryPrimitives.ReadInt32LittleEndian(e);
                    if (next == 0) break;
                    at += next;
                }
            }
    }

    private static void Add(List<FolderEntry> list, ReadOnlySpan<byte> e, string folderPath)
    {
        var name = MemoryMarshal.Cast<byte, char>(e.Slice(NameAt, BinaryPrimitives.ReadInt32LittleEndian(e[60..])));
        if (name is "." or "..") return;
        var attributes = (FileAttributes)BinaryPrimitives.ReadInt32LittleEndian(e[56..]);
        bool folder = (attributes & FileAttributes.Directory) != 0;
        long Time(ReadOnlySpan<byte> d, int at) => BinaryPrimitives.ReadInt64LittleEndian(d[at..]);
        long length = Time(e, 40), allocated = Time(e, 48);
        // For files with holes (images of virtual machines, downloads that are not finished) the list may say 0. They are
        // few, so Windows is asked about each, and about everything else that seems to take nothing; not about files in the
        // cloud, for which that is true. Up to about 1 KB lies in the file table itself.
        if (!folder && ((attributes & FileAttributes.SparseFile) != 0 || allocated == 0 && length > 1024) && ((int)attributes & 0x441000) == 0 && OnDrive(Path.Combine(folderPath, name.ToString())) is { } real) allocated = real;
        list.Add(new(folder || allocated >= DiskUsage.MiB ? name.ToString() : null, folder, (attributes & FileAttributes.ReparsePoint) != 0, length, allocated, Time(e, 96), FileDates.Newest(Time(e, 8), Time(e, 24), Time(e, 16), DateTime.UtcNow.ToFileTimeUtc())));
    }

    /// <summary>What a file takes on the drive; null when Windows does not tell.</summary>
    internal static long? OnDrive(string file)
    {
        uint low = GetCompressedFileSize(file, out uint high);
        return low == uint.MaxValue && Marshal.GetLastWin32Error() != 0 ? null : (long)high << 32 | low;
    }

    private static List<FolderEntry> Plain(string path) => new DirectoryInfo(path)
        .EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false, ReturnSpecialDirectories = false })
        .Select(i =>
        {
            long length = i is FileInfo f ? f.Length : 0;
            static long Ticks(DateTime t) => t.Year > 1601 ? t.ToFileTimeUtc() : 0;
            return new FolderEntry(i.Name, i is DirectoryInfo, (i.Attributes & FileAttributes.ReparsePoint) != 0, length, length, 0, FileDates.Newest(Ticks(i.CreationTimeUtc), Ticks(i.LastWriteTimeUtc), Ticks(i.LastAccessTimeUtc), DateTime.UtcNow.ToFileTimeUtc()));
        }).ToList();

    private static Exception Error(int code, string path) => code is 5 or 1314 ? new UnauthorizedAccessException(path) : new IOException($"{path}: error {code}", unchecked((int)0x80070000 | code));

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    [DllImport("kernel32.dll", EntryPoint = "GetCompressedFileSizeW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetCompressedFileSize(string file, out uint high);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int kind, byte* data, int size);
}
