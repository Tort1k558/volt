using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Volt.Windows.Cleanup;

/// <summary>
/// Deletes a file only when it really lies where it is thought to be. Between listing and deleting, a folder may have been
/// exchanged for a link; deleting by name would then reach into any place of the PC, and Volt usually has administrator
/// rights. Here the file is opened first, Windows says where it really is, and that very file is deleted.
/// </summary>
internal static class SafeDelete
{
    /// <param name="folders">Real paths (see <see cref="RealPath"/>) of the folders the file must be in.</param>
    /// <returns>False when it is in use, protected, already gone or somewhere else.</returns>
    public static bool File(string path, IReadOnlyList<string> folders)
    {
        // Shared with nobody: whoever has the file open still needs it, even if he would allow it to be deleted.
        using var file = CreateFile(Long(path), Delete, 0, IntPtr.Zero, OpenExisting, OpenLinkItself, IntPtr.Zero);
        if (file.IsInvalid || Where(file) is not { } real || !folders.Any(f => real.StartsWith(f + '\\', StringComparison.OrdinalIgnoreCase))) return false;
        uint flags = 0x1 | 0x2 | 0x10; // delete, at once, even if marked read-only
        if (SetFileInformationByHandle(file, 21, ref flags, sizeof(uint))) return true;
        if (Marshal.GetLastWin32Error() is not (1 or 50 or 87)) return false;
        flags = 1; // file systems without the newer way (FAT32, exFAT)
        return SetFileInformationByHandle(file, 4, ref flags, 1);
    }

    /// <summary>Where a folder really is, with every link on the way resolved. Null when it does not exist.</summary>
    public static string? RealPath(string folder)
    {
        using var h = CreateFile(Long(folder), 0, 7, IntPtr.Zero, OpenExisting, BackupSemantics, IntPtr.Zero);
        return h.IsInvalid ? null : Where(h)?.TrimEnd('\\');
    }

    private static string? Where(SafeFileHandle file)
    {
        var text = new char[33000];
        uint n = GetFinalPathNameByHandle(file, text, (uint)text.Length, 0);
        return n == 0 || n >= text.Length ? null : new string(text, 0, (int)n);
    }

    private static string Long(string path) => path.StartsWith(@"\\", StringComparison.Ordinal) ? path : @"\\?\" + Path.GetFullPath(path);

    private const uint Delete = 0x10000, OpenExisting = 3, OpenLinkItself = 0x00200000, BackupSemantics = 0x02000000;
    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandle(SafeFileHandle file, [Out] char[] path, uint length, uint flags);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file, int kind, ref uint information, uint size);
}
