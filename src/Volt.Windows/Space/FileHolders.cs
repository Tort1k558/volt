using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Volt.Windows.Space;

/// <param name="Name">The program with ".exe", or "" when it ended meanwhile.</param>
/// <param name="Count">How many of the looked at files and folders it holds.</param>
/// <param name="Example">One of them.</param>
public sealed record FileHolder(int Pid, string Name, int Count, string Example);

/// <param name="Looked">Files and folders asked about.</param>
/// <param name="Refused">Those Windows did not let us ask about.</param>
/// <param name="Complete">False when the time ran out in a very large folder.</param>
public sealed record HolderReport(IReadOnlyList<FileHolder> Holders, int Looked, int Refused, bool Complete);

/// <summary>
/// "The action can't be completed because the file is open in another program", and Windows often does not say in which. It knows:
/// every file and folder can be asked for the processes that have it open. Only looks; nothing is closed.
/// </summary>
public static unsafe class FileHolders
{
    public static HolderReport Who(string path, TimeSpan limit, CancellationToken token = default)
    {
        var found = new Dictionary<int, (int Count, string Example)>();
        int looked = 0, refused = 0;
        bool complete = true;
        var clock = Stopwatch.StartNew();
        byte* buffer = (byte*)NativeMemory.Alloc(BufferSize);
        try
        {
            foreach (string item in Items(path))
            {
                token.ThrowIfCancellationRequested();
                if (clock.Elapsed > limit) { complete = false; break; }
                looked++;
                if (!Ask(item, buffer, found)) refused++;
            }
        }
        finally { NativeMemory.Free(buffer); }
        return new([.. found.Select(f => new FileHolder(f.Key, NameOf(f.Key), f.Value.Count, f.Value.Example)).OrderByDescending(h => h.Count)], looked, refused, complete);
    }

    /// <summary>The thing itself and everything in it. Links are not followed: what they lead to does not hinder.</summary>
    private static IEnumerable<string> Items(string path)
    {
        yield return path;
        if (!Directory.Exists(path)) yield break;
        foreach (string item in Directory.EnumerateFileSystemEntries(path, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
            yield return item;
    }

    private const uint BufferSize = 64 << 10;

    private static bool Ask(string path, byte* buffer, Dictionary<int, (int Count, string Example)> found)
    {
        const uint readAttributes = 0x80, shareAll = 7, openExisting = 3, backupSemantics = 0x02000000, openReparsePoint = 0x00200000;
        const int processesUsingFile = 47;
        // Reading attributes only disturbs nobody, works while others lock the file, and does not count as "using" it.
        using var file = CreateFileW(path.StartsWith(@"\\", StringComparison.Ordinal) ? path : @"\\?\" + path, readAttributes, shareAll, IntPtr.Zero, openExisting, backupSemantics | openReparsePoint, IntPtr.Zero);
        if (file.IsInvalid) return false;
        if (NtQueryInformationFile(file, out _, buffer, BufferSize, processesUsingFile) != 0) return false;
        uint count = Math.Min(*(uint*)buffer, (BufferSize - 8) / 8);
        for (uint i = 0; i < count; i++)
        {
            int pid = (int)((nint*)(buffer + 8))[i];
            found[pid] = found.TryGetValue(pid, out var f) ? (f.Count + 1, f.Example) : (1, path);
        }
        return true;
    }

    private static string NameOf(int pid)
    {
        if (pid == 4) return "System";
        try { using var p = Process.GetProcessById(pid); return p.ProcessName + ".exe"; }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return ""; }
    }

    [StructLayout(LayoutKind.Sequential)] private struct IoStatus { public nint Status, Information; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
    [DllImport("ntdll.dll")] private static extern int NtQueryInformationFile(SafeFileHandle file, out IoStatus status, byte* buffer, uint size, int kind);
}
