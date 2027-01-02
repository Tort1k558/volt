using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace Volt.Windows.Space;

/// <summary>
/// What belongs to a file besides its content: further streams ("file:name"), who may read it, its dates, and whether it is compressed or
/// has holes. A copy made by reading and writing loses all of it, and after a move nobody has the original any more. All paths are literal
/// (see <see cref="Inventory.RawPath"/>).
/// </summary>
public static class FileExtras
{
    private const int Chunk = 1 << 20;

    /// <summary>Names as Windows gives them, ":name:$DATA"; without the content itself.</summary>
    internal static List<(string Name, long Length)> Streams(string path)
    {
        var list = new List<(string, long)>();
        IntPtr find = FindFirstStreamW(path, 0, out var d, 0);
        if (find == -1)
        {
            int error = Marshal.GetLastWin32Error();
            if (error is 38 or 87 or 50 or 1) return list; // none, or a file system without streams
            throw new IOException($"{path}: error {error}", unchecked((int)0x80070000 | error));
        }
        try { do if (d.Name != "::$DATA") list.Add((d.Name, d.Size)); while (FindNextStreamW(find, out d)); }
        finally { FindClose(find); }
        return list;
    }

    /// <summary>Copies all further streams and reads them back from the copy.</summary>
    internal static void CopyStreams(string from, string to, CancellationToken token)
    {
        var buffer = new byte[Chunk];
        foreach (var (name, _) in Streams(from))
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using (var input = new FileStream(Open(from + name, 0x80000000, 3, 3), FileAccess.Read, 1))
            using (var output = new FileStream(Open(to + name, 0x40000000, 0, 2), FileAccess.Write, 1))
            {
                for (int n; (n = input.Read(buffer)) > 0;) { token.ThrowIfCancellationRequested(); hash.AppendData(buffer, 0, n); output.Write(buffer, 0, n); }
                output.Flush(flushToDisk: true);
            }
            using var check = new FileStream(Open(to + name, 0x80000000, 1, 3), FileAccess.Read, 1);
            if (!SHA256.HashData(check).AsSpan().SequenceEqual(hash.GetHashAndReset())) throw new MoveException("mismatch", to + name);
        }
    }

    private static SafeFileHandle Open(string path, uint access, uint share, uint how)
    {
        var handle = CreateFile(path, access, share, IntPtr.Zero, how, 0x02000000, IntPtr.Zero);
        if (!handle.IsInvalid) return handle;
        int error = Marshal.GetLastWin32Error();
        handle.Dispose();
        throw error is 5 or 1314 ? new UnauthorizedAccessException(path) : new IOException($"{path}: error {error}", unchecked((int)0x80070000 | error));
    }

    /// <summary>A compressed file or one with holes would suddenly need its full length. To be called while the copy is empty.</summary>
    internal static void TakeForm(string path, FileAttributes of)
    {
        if ((of & (FileAttributes.Compressed | FileAttributes.SparseFile)) == 0) return;
        try
        {
            using var file = Open(path, 0xC0000000, 7, 3);
            if ((of & FileAttributes.Compressed) != 0) DeviceIoControl(file, 0x0009C040, [1, 0], 2, IntPtr.Zero, 0, out _, IntPtr.Zero);
            if ((of & FileAttributes.SparseFile) != 0) DeviceIoControl(file, 0x000900C4, null, 0, IntPtr.Zero, 0, out _, IntPtr.Zero);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* it only takes more room then */ }
    }

    /// <summary>Puts a second name of <paramref name="file"/> in the place of an equal copy. False when that is not possible; the copy is there then as before.</summary>
    internal static bool SameFile(string file, string copy)
    {
        string name = copy + ".volt-link";
        if (!CreateHardLinkW(name, file, IntPtr.Zero)) return false;
        File.Move(name, copy, overwrite: true);
        return true;
    }

    /// <summary>A file made with administrator rights belongs to the administrators. Giving it to others than oneself needs a right Volt may not have.</summary>
    private static void Owner(string from, string to, bool folder)
    {
        static FileSystemSecurity Ask(string path, bool folder) => folder ? new DirectoryInfo(path).GetAccessControl(AccessControlSections.Owner) : new FileInfo(path).GetAccessControl(AccessControlSections.Owner);
        if (Ask(from, folder).GetOwner(typeof(SecurityIdentifier)) is not { } owner || owner.Equals(Ask(to, folder).GetOwner(typeof(SecurityIdentifier)))) return;
        try
        {
            if (folder) { var s = new DirectorySecurity(); s.SetOwner(owner); new DirectoryInfo(to).SetAccessControl(s); }
            else { var s = new FileSecurity(); s.SetOwner(owner); new FileInfo(to).SetAccessControl(s); }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException or IOException) { /* who may read and write it is what counts, and that is kept */ }
    }

    private static FileSystemSecurity Security(string path, bool folder) => folder
        ? new DirectoryInfo(path).GetAccessControl(AccessControlSections.Access) : new FileInfo(path).GetAccessControl(AccessControlSections.Access);

    private static void Put(string path, bool folder, string rules)
    {
        if (folder) { var s = new DirectorySecurity(); s.SetSecurityDescriptorSddlForm(rules, AccessControlSections.Access); new DirectoryInfo(path).SetAccessControl(s); }
        else { var s = new FileSecurity(); s.SetSecurityDescriptorSddlForm(rules, AccessControlSections.Access); new FileInfo(path).SetAccessControl(s); }
    }

    /// <summary>Who may do what, whether given here or taken from the folder around it.</summary>
    private static List<string> Rules(FileSystemSecurity s) => [.. s.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
        .Select(r => $"{r.IdentityReference.Value} {r.AccessControlType} {(int)r.FileSystemRights:X} {r.InheritanceFlags} {r.PropagationFlags}").Distinct().Order(StringComparer.Ordinal)];

    /// <summary>
    /// The folder that is moved leaves the folder it took its permissions from: it lay in the profile, where nobody else can read, and a new
    /// drive lets every user read. So what held there is written down here. Back home it takes them from the folder around it again when
    /// that means the same.
    /// </summary>
    internal static void RootAccess(string from, string to)
    {
        Owner(from, to, true);
        var wanted = Security(from, true);
        if (Rules(wanted).SequenceEqual(Rules(Security(to, true)))) return;
        wanted.SetAccessRuleProtection(isProtected: true, preserveInheritance: true);
        Put(to, true, wanted.GetSecurityDescriptorSddlForm(AccessControlSections.Access));
    }

    /// <summary>Everybody, every user of this PC, everybody who is signed in, and guests.</summary>
    private static readonly SecurityIdentifier[] Others = [new(WellKnownSidType.WorldSid, null), new(WellKnownSidType.BuiltinUsersSid, null), new(WellKnownSidType.AuthenticatedUserSid, null), new(WellKnownSidType.BuiltinGuestsSid, null), new(WellKnownSidType.InteractiveSid, null)];

    private static bool Reads(FileSystemAccessRule r) => r.AccessControlType == AccessControlType.Allow && (Plain(r.FileSystemRights) & FileSystemRights.ReadData) != 0 && Others.Contains(r.IdentityReference);

    /// <summary>"Everything" and "reading" in the short form in which Windows keeps what is meant for things to come. .NET does not accept it back.</summary>
    private static FileSystemRights Plain(FileSystemRights r)
    {
        uint raw = (uint)r, plain = raw & (uint)FileSystemRights.FullControl;
        if ((raw & 0x10000000) != 0) plain |= (uint)FileSystemRights.FullControl;
        if ((raw & 0x80000000) != 0) plain |= (uint)FileSystemRights.Read;
        if ((raw & 0x40000000) != 0) plain |= (uint)FileSystemRights.Write;
        if ((raw & 0x20000000) != 0) plain |= (uint)FileSystemRights.ReadAndExecute;
        return (FileSystemRights)plain;
    }

    /// <summary>The first thing inside that others may read because of a folder around it; null when there is none, or none among so many.</summary>
    private static string? OpenInside(string folder, int most)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var item in new DirectoryInfo(Inventory.RawPath.Of(folder)).EnumerateFileSystemInfos("*", options).Take(most))
            try { if (Security(item.FullName, item is DirectoryInfo).GetAccessRules(false, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Any(Reads)) return Inventory.RawPath.Plain(item.FullName); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { /* gone, or closed even to us */ }
        return null;
    }

    /// <summary>What a folder passes on to new folders in it; empty when it is no longer there.</summary>
    private static List<FileSystemAccessRule> PassedOn(string? folder)
    {
        if (folder is null || !Directory.Exists(folder)) return [];
        return [.. Security(folder, true).GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Where(r => (r.InheritanceFlags & InheritanceFlags.ContainerInherit) != 0)];
    }

    /// <summary>Whether others may read the moved folder although they could not where it came from. False also when nobody can tell.</summary>
    public static bool OpenToOthers(string source, string target)
    {
        try
        {
            if (!Directory.Exists(target)) return false;
            return Security(target, true).GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Any(Reads) is var open && !PassedOn(Path.GetDirectoryName(source)).Any(Reads)
                // Closing may have broken off half-way: the folder itself is closed then, and what lies in it is not.
                && (open || OpenInside(target, 20_000) is not null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { return false; }
    }

    /// <summary>
    /// Gives the moved folder the permissions it would have in its old place; where that is not known, only its owner, Windows and the
    /// administrators. Windows passes them on to everything inside; what was set for single files stays, and so does what somebody was
    /// given by name: a service that reads the models, or a second person.
    /// </summary>
    /// <exception cref="MoveException">Something is still open: it belongs to somebody else, mostly to the administrators.</exception>
    public static void CloseToOthers(string source, string target)
    {
        var rules = PassedOn(Path.GetDirectoryName(source));
        var byName = Security(target, true).GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Where(r => !Others.Contains(r.IdentityReference)).ToList();
        var owner = new DirectoryInfo(target).GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
        var now = new DirectorySecurity();
        now.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        const InheritanceFlags all = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        if (rules.Count == 0)
        {
            foreach (var who in new[] { owner, WindowsIdentity.GetCurrent().User, new(WellKnownSidType.LocalSystemSid, null), new(WellKnownSidType.BuiltinAdministratorsSid, null) }.OfType<SecurityIdentifier>().Distinct())
                now.AddAccessRule(new(who, FileSystemRights.FullControl, all, PropagationFlags.None, AccessControlType.Allow));
        }
        foreach (var r in rules)
        {
            // "Only for what lies in it" means this folder: it lay in there. Only "whoever makes something" stays a rule for things to come.
            bool maker = r.IdentityReference is SecurityIdentifier id && (id.IsWellKnown(WellKnownSidType.CreatorOwnerSid) || id.IsWellKnown(WellKnownSidType.CreatorGroupSid));
            bool once = (r.PropagationFlags & PropagationFlags.NoPropagateInherit) != 0;
            if (!(maker && once)) now.AddAccessRule(new(r.IdentityReference, Plain(r.FileSystemRights), once ? InheritanceFlags.None : r.InheritanceFlags, maker ? PropagationFlags.InheritOnly : PropagationFlags.None, r.AccessControlType));
            if (maker && owner is not null && r.IdentityReference.Equals(new SecurityIdentifier(WellKnownSidType.CreatorOwnerSid, null))) now.AddAccessRule(new(owner, Plain(r.FileSystemRights), InheritanceFlags.None, PropagationFlags.None, r.AccessControlType));
        }
        foreach (var r in byName) now.AddAccessRule(new(r.IdentityReference, Plain(r.FileSystemRights), r.InheritanceFlags, r.PropagationFlags, r.AccessControlType));
        try { new DirectoryInfo(target).SetAccessControl(now); }
        catch (UnauthorizedAccessException) { throw new MoveException("open", target); }
        // Windows leaves out in silence what it may not change.
        if (OpenInside(target, int.MaxValue) is { } left) throw new MoveException("open", left);
    }

    /// <summary>
    /// What has been set for this file itself. Everything else comes from the folder around it, here as there. Mostly: a file that was moved
    /// into its folder still has the rules of the one before, and "whoever made it" becomes the administrators when Volt runs with their
    /// rights. Then all that held there is written down for this file.
    /// </summary>
    internal static void OwnAccess(string from, string to, bool folder)
    {
        Owner(from, to, folder);
        var s = Security(from, folder);
        if (s.AreAccessRulesProtected || s.GetAccessRules(true, false, typeof(SecurityIdentifier)).Count > 0) Put(to, folder, s.GetSecurityDescriptorSddlForm(AccessControlSections.Access));
        if (Rules(s).SequenceEqual(Rules(Security(to, folder)))) return;
        s.SetAccessRuleProtection(isProtected: true, preserveInheritance: true);
        Put(to, folder, s.GetSecurityDescriptorSddlForm(AccessControlSections.Access));
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StreamData { public long Size; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 296)] public string Name; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindFirstStreamW(string file, int level, out StreamData data, uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FindNextStreamW(IntPtr find, out StreamData data);
    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FindClose(IntPtr find);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLinkW(string name, string existing, IntPtr security);
    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[]? input, int inputSize, IntPtr output, int outputSize, out int returned, IntPtr overlapped);
}
