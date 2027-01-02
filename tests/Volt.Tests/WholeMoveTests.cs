using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using Volt.Windows.Space;

namespace Volt.Tests;

/// <summary>A folder that is moved and brought back: everything that can be seen of a file is compared, not only its content.</summary>
public sealed class WholeMoveTests : IDisposable
{
    private readonly string _home = Path.Combine(Path.GetTempPath(), "volt-whole-" + Guid.NewGuid().ToString("N"));
    private string Source => Path.Combine(_home, "private", "backup");
    /// <summary>On the servers a real second drive, elsewhere another folder.</summary>
    private readonly string _away = Environment.GetEnvironmentVariable("VOLT_TEST_DRIVE") is { Length: > 0 } other ? other + "volt-whole-" + Guid.NewGuid().ToString("N") : VirtualDrive.Here && Directory.Exists(@"D:\") ? @"D:\volt-whole-" + Guid.NewGuid().ToString("N") : Path.Combine(Path.GetTempPath(), "volt-whole-away-" + Guid.NewGuid().ToString("N"));
    private string Target => Path.Combine(_away, "VoltMoved", "backup");
    private static string Raw(string path) => @"\\?\" + path;
    private static readonly SecurityIdentifier Me = WindowsIdentity.GetCurrent().User!, Everyone = new(WellKnownSidType.WorldSid, null), Guests = new(WellKnownSidType.BuiltinGuestsSid, null);

    public WholeMoveTests()
    {
        FolderMover.AllowSameDrive = true;
        Directory.CreateDirectory(Path.Combine(_home, "private"));
        Directory.CreateDirectory(Path.GetDirectoryName(Target)!);
        // As in a profile: only the owner, Windows and administrators. The other drive lets everybody read, as new drives do.
        Only(Path.Combine(_home, "private"), Me, new(WellKnownSidType.LocalSystemSid, null), new(WellKnownSidType.BuiltinAdministratorsSid, null));
        Only(_away, Me, new(WellKnownSidType.BuiltinAdministratorsSid, null), Everyone);
        Directory.CreateDirectory(Source);
    }

    public void Dispose()
    {
        if (FolderMover.IsLink(Source)) Directory.Delete(Source);
        foreach (string root in new[] { _home, _away })
        {
            foreach (var f in new DirectoryInfo(Raw(root)).EnumerateFileSystemInfos("*", SearchOption.AllDirectories)) f.Attributes &= ~FileAttributes.ReadOnly;
            Directory.Delete(Raw(root), true);
        }
    }

    private static void Only(string folder, params SecurityIdentifier[] who)
    {
        var s = new DirectorySecurity();
        s.SetAccessRuleProtection(true, false);
        foreach (var w in who) s.AddAccessRule(new(w, w == Everyone ? FileSystemRights.ReadAndExecute : FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        new DirectoryInfo(folder).SetAccessControl(s);
    }

    private static void Date(string path, int day, bool folder = false)
    {
        var (made, written) = (new DateTime(2020, 1, day, 1, 2, 3, DateTimeKind.Utc).AddTicks(1234567), new DateTime(2021, 2, day, 4, 5, 6, DateTimeKind.Utc).AddTicks(7654321));
        if (folder) { Directory.SetCreationTimeUtc(Raw(path), made); Directory.SetLastWriteTimeUtc(Raw(path), written); }
        else { File.SetCreationTimeUtc(Raw(path), made); File.SetLastWriteTimeUtc(Raw(path), written); }
    }

    private string Make(string name, byte[] data)
    {
        string path = Path.Combine(Source, name);
        Directory.CreateDirectory(Path.GetDirectoryName(Raw(path))!);
        File.WriteAllBytes(Raw(path), data);
        return path;
    }

    private static byte[] Bytes(int n, int seed = 1) { var b = new byte[n]; new Random(seed).NextBytes(b); return b; }

    private void Fill()
    {
        string a = Make("a.txt", "alpha"u8.ToArray());
        File.WriteAllText(a + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3");
        File.WriteAllBytes(a + ":extra", Bytes(200_000, 7));
        Make("empty.txt", []);
        File.WriteAllText(Path.Combine(Source, "empty.txt") + ":note", "only here");
        string longName = Path.Combine(Enumerable.Repeat("a folder with quite a long name", 9).Append("deep.bin").ToArray());
        Make(longName, Bytes(1_500_000, 2));
        Make("nul", "a name of a device"u8.ToArray());
        Make(@"sub\con.txt", "another"u8.ToArray());
        string read = Make(@"sub\read only.bin", Bytes(5000, 3));
        File.WriteAllText(read + ":s", "stream of a read-only file");
        Make("фото ☃ é.jpg", Bytes(3000, 4));
        Directory.CreateDirectory(Path.Combine(Source, "empty folder"));
        File.WriteAllText(Path.Combine(Source, "sub") + ":folder note", "belongs to the folder");
        File.WriteAllText(Source + ":root note", "belongs to the whole");
        string packed = Make("packed.txt", new byte[2_000_000]);
        Assert.True(Control(packed, 0x0009C040, BitConverter.GetBytes((ushort)1)));
        string holes = Make("holes.vhdx", []);
        Assert.True(Control(holes, 0x000900C4, null));
        using (var f = new FileStream(holes, FileMode.Open)) { f.SetLength(64 << 20); f.Position = 32 << 20; f.Write(Bytes(100_000, 5)); }
        string one = Make("one.bin", Bytes(9000, 8));
        Assert.True(CreateHardLinkW(Path.Combine(Source, "sub", "two.bin"), one, 0));
        var mine = new FileSecurity();
        mine.SetOwner(Me);
        new FileInfo(Make("mine.txt", "x"u8.ToArray())).SetAccessControl(mine);
        // Somebody else may see exactly one file, and one is closed to guests.
        string shared = Make(@"sub\shared.txt", "for all"u8.ToArray());
        var s = new FileInfo(shared).GetAccessControl();
        s.AddAccessRule(new(Everyone, FileSystemRights.Read, AccessControlType.Allow));
        s.AddAccessRule(new(Guests, FileSystemRights.Read, AccessControlType.Deny));
        new FileInfo(shared).SetAccessControl(s);
        foreach (var f in new DirectoryInfo(Raw(Source)).EnumerateFiles("*", SearchOption.AllDirectories)) Date(f.FullName[4..], f.Name is "one.bin" or "two.bin" ? 8 : 1 + f.Name.Length % 20);
        File.SetAttributes(read, FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.NotContentIndexed);
        foreach (var d in new DirectoryInfo(Raw(Source)).EnumerateDirectories("*", SearchOption.AllDirectories).OrderByDescending(d => d.FullName.Length)) Date(d.FullName[4..], 5, folder: true);
        Date(Source, 9, folder: true);
        new DirectoryInfo(Source).Attributes |= FileAttributes.Hidden;
    }

    /// <summary>One line for everything: name, content, dates, attributes, who may do what, and all streams.</summary>
    private static SortedDictionary<string, string> Look(string root)
    {
        var all = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var i in new DirectoryInfo(Raw(root)).EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }).Prepend(new DirectoryInfo(Raw(root))))
        {
            string content = i is FileInfo f ? f.Length + " " + Hash(f.FullName) : "folder";
            FileSystemSecurity s = i is FileInfo g ? g.GetAccessControl() : ((DirectoryInfo)i).GetAccessControl();
            string access = string.Join(",", s.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Select(r => $"{r.IdentityReference.Value}:{r.AccessControlType}:{(int)r.FileSystemRights:X}").Order().Distinct());
            string streams = string.Join(",", Streams(i.FullName).Order().Select(n => n + "=" + Hash(i.FullName + n[..^6])));
            all[Path.GetRelativePath(Raw(root), i.FullName)] = $"{content} | made {i.CreationTimeUtc:O} written {i.LastWriteTimeUtc:O} | {i.Attributes & ~FileAttributes.Directory} | {s.GetOwner(typeof(SecurityIdentifier))} {access} | {streams}";
        }
        return all;
    }

    private static string Hash(string path) { using var f = new FileStream(path, FileMode.Open, FileAccess.Read); return Convert.ToHexString(SHA256.HashData(f))[..12]; }

    private static List<string> Streams(string path)
    {
        var list = new List<string>();
        IntPtr find = FindFirstStreamW(path, 0, out var d, 0);
        if (find == -1) return list;
        do if (d.Name != "::$DATA") list.Add(d.Name); while (FindNextStreamW(find, out d));
        FindClose(find);
        return list;
    }

    private static void Same(SortedDictionary<string, string> before, SortedDictionary<string, string> after)
    {
        var wrong = before.Keys.Union(after.Keys).Where(k => before.GetValueOrDefault(k) != after.GetValueOrDefault(k)).Select(k => $"{k}\n   before {before.GetValueOrDefault(k)}\n   after  {after.GetValueOrDefault(k)}").ToList();
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    [Fact]
    public void Nothing_of_the_files_is_lost_on_the_way_and_back()
    {
        Fill();
        var before = Look(Source);
        bool inherited = !new DirectoryInfo(Source).GetAccessControl().AreAccessRulesProtected;
        Assert.Null(FolderMover.Move(Source, Target, default).Leftover);
        Same(before, Look(Target));
        File.WriteAllText(Path.Combine(Target, "one.bin"), "changed");
        Assert.Equal("changed", File.ReadAllText(Path.Combine(Source, "sub", "two.bin"))); // still one file, also through the link
        File.WriteAllBytes(Path.Combine(Target, "one.bin"), Bytes(9000, 8));
        Date(Path.Combine(Target, "one.bin"), 8);
        Assert.Null(FolderMover.Restore(Source, Target, default).Leftover);
        Same(before, Look(Source));
        // It takes its permissions from the folder around it again, as it did before.
        Assert.Equal(inherited, !new DirectoryInfo(Source).GetAccessControl().AreAccessRulesProtected);
    }

    /// <summary>What is shown to people names a folder as they know it.</summary>
    [Fact]
    public void Messages_have_ordinary_paths()
    {
        File.WriteAllText(Raw(Path.Combine(Source, "a.")), "x");
        var ex = Assert.Throws<MoveException>(() => FolderMover.Move(Source, Target, default));
        Assert.Equal(("names", Path.Combine(Source, "a.")), (ex.Key, ex.Detail));
    }

    /// <summary>A copy of a phone lay in the profile, where nobody else could read it. A new drive lets every user read everything.</summary>
    [Fact]
    public void Others_cannot_read_it_in_its_new_place()
    {
        Make("message.db", "private"u8.ToArray());
        FolderMover.Move(Source, Target, default);
        foreach (string path in new[] { Target, Path.Combine(Target, "message.db") })
        {
            FileSystemSecurity s = Directory.Exists(path) ? new DirectoryInfo(path).GetAccessControl() : new FileInfo(path).GetAccessControl();
            Assert.DoesNotContain(s.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>(), r => r.IdentityReference == Everyone);
        }
    }

    /// <summary>As versions up to beta.37 left it: content and link are there, the permissions are those of the new drive.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_folder_moved_earlier_can_be_closed_again(bool home)
    {
        string file = Path.Combine(Target, "sub", "message.db");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "private");
        Directory.Delete(Source);
        FolderMover.CreateJunction(Source, Target);
        static bool Open(string path) => new FileInfo(path).GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Any(r => r.IdentityReference == Everyone);
        Volt.Desktop.Services.MovedFolder moved = new() { Source = Source, Target = Target };
        Assert.True(Open(file));
        Assert.Equal([moved], Volt.Desktop.ViewModels.SpaceViewModel.OpenOnes([moved, new() { Source = Source, Target = Target, AccessKnown = true }]));
        string source = home ? Source : @"C:\no such folder\backup";
        FileExtras.CloseToOthers(source, Target);
        Assert.False(Open(file));
        Assert.False(FileExtras.OpenToOthers(source, Target));
        Assert.Equal("private", File.ReadAllText(file)); // and its owner still can
        File.WriteAllText(Path.Combine(Target, "new.txt"), "x");
        Assert.False(Open(Path.Combine(Target, "new.txt")));
    }

    /// <summary>A folder that everybody could read before needs no warning.</summary>
    [Fact]
    public void What_was_open_at_home_is_no_finding()
    {
        Only(Path.Combine(_home, "private"), Me, new(WellKnownSidType.BuiltinAdministratorsSid, null), Everyone);
        Directory.CreateDirectory(Target);
        Assert.False(FileExtras.OpenToOthers(Source, Target));
    }

    [Fact]
    public void Names_that_differ_in_case_only_are_not_mixed()
    {
        string inner = Path.Combine(Source, "linux");
        Directory.CreateDirectory(inner);
        if (!Control(inner, 0, [1])) return; // this Windows has no such folders
        Directory.CreateDirectory(Path.Combine(inner, "Data"));
        Directory.CreateDirectory(Path.Combine(inner, "data"));
        File.WriteAllText(Path.Combine(inner, "Data", "x"), "1");
        File.WriteAllText(Path.Combine(inner, "data", "y"), "2");
        Assert.Equal("case", Assert.Throws<MoveException>(() => FolderMover.Move(Source, Target, default)).Key);
        Assert.True(File.Exists(Path.Combine(inner, "Data", "x")) && File.Exists(Path.Combine(inner, "data", "y")) && !FolderMover.IsLink(Source));
    }

    /// <summary>FSCTL for a file or folder; code 0 makes a folder tell upper from lower case.</summary>
    private static bool Control(string path, uint code, byte[]? input)
    {
        using var h = CreateFileW(Raw(path), 0xC0000000, 7, 0, 3, 0x02000000, 0);
        if (code == 0) return SetFileInformationByHandle(h, 23, [1, 0, 0, 0], 4);
        return DeviceIoControl(h, code, input, input?.Length ?? 0, 0, 0, out _, 0);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StreamData { public long Size; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 296)] public string Name; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr FindFirstStreamW(string file, int level, out StreamData data, uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool FindNextStreamW(IntPtr find, out StreamData data);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CreateHardLinkW(string name, string existing, IntPtr security);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool FindClose(IntPtr find);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetFileInformationByHandle(SafeFileHandle file, int kind, byte[] data, int size);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[]? input, int size, IntPtr output, int outputSize, out int got, IntPtr overlapped);
}
