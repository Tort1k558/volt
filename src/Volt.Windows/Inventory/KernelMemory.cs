using System.Buffers.Binary;
using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using Volt.Windows.Interop;

namespace Volt.Windows.Inventory;

/// <param name="Bytes">What the drivers and Windows itself hold in this part of memory.</param>
/// <param name="Resident">It cannot be moved to the page file.</param>
/// <param name="Tag">Four letters that name the largest holder; "" when none stands out or Windows does not tell.</param>
/// <param name="Drivers">The driver of another maker that works with this mark, when it is the only one.</param>
public sealed record KernelHoard(long Bytes, bool Resident, string Tag, IReadOnlyList<string> Drivers);

/// <summary>
/// Memory that no program holds. A driver that forgets to give it back fills the PC within hours, and the Task Manager shows no
/// culprit. Windows keeps count by marks of four letters; whose mark it is, the driver files tell.
/// </summary>
public static class KernelMemory
{
    /// <summary>Null while the amount is within what a busy PC needs.</summary>
    public static KernelHoard? Find()
    {
        var info = new Native.PERFORMANCE_INFORMATION { cb = (uint)Marshal.SizeOf<Native.PERFORMANCE_INFORMATION>() };
        if (!Native.GetPerformanceInfo(ref info, info.cb)) return null;
        long page = (long)info.PageSize, ram = (long)info.PhysicalTotal * page, paged = (long)info.KernelPaged * page, resident = (long)info.KernelNonpaged * page;
        if (TooMuch(resident, ram, true) is false && TooMuch(paged, ram, false) is false) return null;
        bool kind = TooMuch(resident, ram, true) && (resident >= paged || !TooMuch(paged, ram, false));
        long all = kind ? resident : paged;
        var (tag, bytes) = Tags(kind).OrderByDescending(t => t.Bytes).FirstOrDefault();
        bool stands = tag is not null && bytes >= all * 0.4;
        return new(all, kind, stands ? tag! : "", stands ? DriversWith(tag!) : []);
    }

    /// <summary>One to three gigabytes are common on a PC with virtual machines; far more is needed before anybody is blamed.</summary>
    internal static bool TooMuch(long bytes, long ram, bool resident) => bytes > (resident ? Math.Max(5L << 29, ram / 10) : Math.Max(4L << 30, ram / 5));

    private static unsafe List<(string Tag, long Bytes)> Tags(bool resident)
    {
        const int poolTags = 22;
        for (uint size = 1 << 20; size <= 16 << 20; size *= 2)
        {
            var buffer = new byte[size];
            fixed (byte* p = buffer) if (Native.NtQuerySystemInformation(poolTags, p, size, out _) == 0) return Parse(buffer, resident);
        }
        return [];
    }

    /// <summary>A count, then entries of 40 bytes: mark, taken, given back and bytes for the part that may be paged, and the same for the other.</summary>
    internal static List<(string Tag, long Bytes)> Parse(ReadOnlySpan<byte> data, bool resident)
    {
        var list = new List<(string, long)>();
        int count = BinaryPrimitives.ReadInt32LittleEndian(data);
        for (int i = 0, at = 8; i < count && at + 40 <= data.Length; i++, at += 40)
            list.Add((Encoding.Latin1.GetString(data.Slice(at, 4)), BinaryPrimitives.ReadInt64LittleEndian(data[(at + (resident ? 32 : 16))..])));
        return list;
    }

    private static List<string> DriversWith(string tag)
    {
        var found = new List<string>();
        try
        {
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            using var search = new ManagementObjectSearcher("SELECT PathName FROM Win32_SystemDriver WHERE State='Running'");
            using var all = search.Get();
            foreach (ManagementBaseObject o in all)
                using (o)
                    try
                    {
                        string path = (o["PathName"] as string ?? "").Replace(@"\??\", "");
                        if (path.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase)) path = Path.Combine(windows, path[12..]);
                        if (!File.Exists(path) || new FileInfo(path).Length > 200 << 20) continue;
                        var about = FileVersionInfo.GetVersionInfo(path);
                        if (about.CompanyName?.Contains("Microsoft", StringComparison.OrdinalIgnoreCase) == true || !Uses(File.ReadAllBytes(path), tag)) continue;
                        found.Add(about.CompanyName is { Length: > 0 } maker ? $"{Path.GetFileName(path)} ({maker.Trim()})" : Path.GetFileName(path));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* the others may still tell */ }
        }
        catch (Exception ex) when (ex is ManagementException or COMException) { return []; }
        return found.Count == 1 ? found : []; // several use the marks of examples by Microsoft; then nobody is blamed
    }

    /// <summary>
    /// Whether the program takes memory with this mark: it stands in an instruction that loads a number. Four letters alone would turn
    /// up by chance in the pictures and tables of large drivers.
    /// </summary>
    internal static bool Uses(ReadOnlySpan<byte> file, string tag)
    {
        Span<byte> mark = stackalloc byte[4];
        if (tag.Length != 4 || Encoding.Latin1.GetBytes(tag, mark) != 4) return false;
        for (int at = 0; file[at..].IndexOf(mark) is >= 0 and var next; at += next + 1)
        {
            int i = at + next;
            if (i >= 1 && file[i - 1] is >= 0xB8 and <= 0xBF || i >= 4 && file[i - 4] == 0xC7 && file[i - 3] == 0x44 && file[i - 2] == 0x24 || i >= 3 && file[i - 3] == 0xC7 && file[i - 2] == 0x45) return true;
        }
        return false;
    }
}
