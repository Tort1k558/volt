using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Volt.Windows.Recovery;
using Volt.Windows.Space;

namespace Volt.Tests;

/// <summary>From the review before beta.38: what people would lose, or others could see, when a folder is moved. Files are made up.</summary>
public sealed class MoveReviewTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "volt-review-" + Guid.NewGuid().ToString("N"));
    private string Source => Path.Combine(_root, "home", "games");
    private string Target => Path.Combine(_root, "away", "games");
    private static readonly SecurityIdentifier Me = WindowsIdentity.GetCurrent().User!, Everyone = new(WellKnownSidType.WorldSid, null), Creator = new(WellKnownSidType.CreatorOwnerSid, null),
        System_ = new(WellKnownSidType.LocalSystemSid, null), Administrators = new(WellKnownSidType.BuiltinAdministratorsSid, null), Users = new(WellKnownSidType.BuiltinUsersSid, null);

    public MoveReviewTests()
    {
        FolderMover.AllowSameDrive = true;
        foreach (string f in new[] { "home", "away", "private" }) Directory.CreateDirectory(Path.Combine(_root, f));
    }

    public void Dispose()
    {
        FolderMover.AllowSameDrive = false;
        if (FolderMover.IsLink(Source)) Directory.Delete(Source);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("icacls.exe", $"\"{_root}\" /reset /t /c /q") { CreateNoWindow = true, UseShellExecute = false })!.WaitForExit();
        foreach (var f in new DirectoryInfo(_root).EnumerateFiles("*", SearchOption.AllDirectories)) f.Attributes = FileAttributes.Normal;
        Directory.Delete(_root, true);
    }

    private static void Allow(string folder, params (SecurityIdentifier Who, FileSystemRights What)[] rules)
    {
        var s = new DirectorySecurity();
        s.SetAccessRuleProtection(true, false);
        foreach (var (who, what) in rules)
            s.AddAccessRule(new(who, what, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, who == Creator ? PropagationFlags.InheritOnly : PropagationFlags.None, AccessControlType.Allow));
        new DirectoryInfo(folder).SetAccessControl(s);
    }

    private static string Rules(string file) => string.Join("; ", new FileInfo(file).GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
        .Select(r => $"{r.IdentityReference} {r.AccessControlType} {r.FileSystemRights}").Distinct().Order(StringComparer.Ordinal));

    // ---- who may read and change ----
    /// <summary>A file that was moved into the folder keeps the rules it took from the folder where it was made. They were not noticed, as none of them is its own.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_file_with_rules_from_elsewhere_keeps_them(bool secret)
    {
        (SecurityIdentifier, FileSystemRights)[] closed = [(Me, FileSystemRights.FullControl), (System_, FileSystemRights.FullControl)], open = [.. closed, (Everyone, FileSystemRights.ReadAndExecute)];
        Allow(Path.Combine(_root, "private"), secret ? closed : open);
        Allow(Path.Combine(_root, "home"), secret ? open : closed);
        Directory.CreateDirectory(Source);
        string made = Path.Combine(_root, "private", "diary.txt"), there = Path.Combine(Source, "diary.txt");
        File.WriteAllText(made, "x");
        File.Move(made, there);
        string before = Rules(there);
        Assert.Equal(!secret, before.Contains(Everyone.Value));
        FolderMover.Move(Source, Target, default);
        Assert.Equal(before, Rules(Path.Combine(Target, "diary.txt")));
        FolderMover.Restore(Source, Target, default);
        Assert.Equal(before, Rules(there));
    }

    /// <summary>As in C:\ProgramData: everybody reads, and only who made a file may change it. Volt with administrator rights made it again, and it was theirs.</summary>
    [Fact]
    public void Who_made_a_file_may_still_change_it()
    {
        Allow(Path.Combine(_root, "home"), (Users, FileSystemRights.ReadAndExecute), (System_, FileSystemRights.FullControl), (Administrators, FileSystemRights.FullControl), (Creator, FileSystemRights.FullControl));
        Directory.CreateDirectory(Source);
        string save = Path.Combine(Source, "save.dat");
        // Made by an ordinary user: the rule for the maker names him.
        var s = new FileSecurity();
        s.SetOwner(Me);
        using (new FileInfo(save).Create(FileMode.CreateNew, FileSystemRights.FullControl, FileShare.None, 1, FileOptions.None, s)) { }
        string before = Rules(save);
        Assert.Contains(Me.Value, before);
        FolderMover.Move(Source, Target, default);
        Assert.Equal(before, Rules(Path.Combine(Target, "save.dat")));
        FolderMover.Restore(Source, Target, default);
        Assert.Equal(before, Rules(save));
    }

    /// <summary>A file its owner may only read: dates and attributes could not be set any more after the rules, and the move gave up.</summary>
    [Fact]
    public void A_file_that_may_only_be_read_is_moved()
    {
        Directory.CreateDirectory(Source);
        string file = Path.Combine(Source, "contract.pdf");
        File.WriteAllText(file, "signed");
        File.SetAttributes(file, FileAttributes.Hidden | FileAttributes.Archive);
        File.SetLastWriteTimeUtc(file, new DateTime(2020, 5, 6, 7, 8, 9, DateTimeKind.Utc));
        var s = new FileSecurity();
        s.SetAccessRuleProtection(true, false);
        s.AddAccessRule(new(Me, FileSystemRights.Read, AccessControlType.Allow));
        new FileInfo(file).SetAccessControl(s);
        string before = Rules(file);
        FolderMover.Move(Source, Target, default);
        string moved = Path.Combine(Target, "contract.pdf");
        Assert.Equal((before, "signed", FileAttributes.Hidden | FileAttributes.Archive, 2020), (Rules(moved), File.ReadAllText(moved), File.GetAttributes(moved), File.GetLastWriteTimeUtc(moved).Year));
    }

    // ---- files ----
    [Fact]
    public void All_names_of_a_file_arrive_and_names_outside_keep_it()
    {
        Directory.CreateDirectory(Source);
        string one = Path.Combine(Source, "0000"), outside = Path.Combine(_root, "private", "outside");
        File.WriteAllText(one, "the same");
        for (int i = 1; i < 1023; i++) Assert.True(CreateHardLinkW(Path.Combine(Source, $"{i:0000}"), one, 0));
        Assert.True(CreateHardLinkW(outside, one, 0)); // the 1024th; Windows allows no more
        Assert.Null(FolderMover.Move(Source, Target, default).Leftover);
        Assert.Equal(1023, Directory.GetFiles(Target).Length);
        Assert.All(Directory.GetFiles(Target), f => Assert.Equal("the same", File.ReadAllText(f)));
        File.WriteAllText(Path.Combine(Target, "0500"), "new");
        Assert.Equal("new", File.ReadAllText(Path.Combine(Target, "1022")));
        Assert.Equal("the same", File.ReadAllText(outside));
    }

    private sealed class AtOnce(Action<MoveProgress> act) : IProgress<MoveProgress> { public void Report(MoveProgress value) => act(value); }

    [Fact]
    public void Two_names_with_different_contents_are_not_joined_and_a_cancel_leaves_everything()
    {
        Directory.CreateDirectory(Source);
        for (int i = 0; i < 40; i++) File.WriteAllBytes(Path.Combine(Source, $"{i:00}"), new byte[1 << 20]);
        string a = Path.Combine(Source, "a"), b = Path.Combine(Source, "b");
        File.WriteAllText(a, "first"); Assert.True(CreateHardLinkW(b, a, 0));
        using var stop = new CancellationTokenSource();
        Assert.ThrowsAny<OperationCanceledException>(() => FolderMover.Move(Source, Target, stop.Token, new AtOnce(p => { if (p.Phase == "verify") stop.Cancel(); })));
        Assert.False(Directory.Exists(Target) || Directory.Exists(Target + FolderMover.PartialSuffix));
        // Replaced between listing and the end, as programs save: a new file under the old name.
        bool done = false;
        void Swap() { if (done) return; done = true; File.Delete(b); File.WriteAllText(b, "other"); }
        var ex = Assert.Throws<MoveException>(() => FolderMover.Move(Source, Target, default, new AtOnce(_ => Swap())));
        Assert.Equal("changed", ex.Key);
        Assert.Equal(("first", "other", 42), (File.ReadAllText(a), File.ReadAllText(b), Directory.GetFiles(Source).Length));
        FolderMover.Move(Source, Target, default);
        Assert.Equal(("first", "other"), (File.ReadAllText(Path.Combine(Target, "a")), File.ReadAllText(Path.Combine(Target, "b"))));
    }

    [Fact, Trait(VirtualDrive.Trait, VirtualDrive.Drives)]
    public void A_drive_that_gets_full_in_the_middle_costs_nothing()
    {
        if (!VirtualDrive.Here) return;
        using var drive = new VirtualDrive("RQP", "vhdx", _ => { });
        drive.Create(2600, "expandable", "NTFS");
        Directory.CreateDirectory(Source);
        for (int i = 0; i < 60; i++) { var d = new byte[2 << 20]; new Random(i).NextBytes(d); File.WriteAllBytes(Path.Combine(Source, $"{i:00}"), d); }
        string target = Path.Combine(drive.Root, "moved", "games"), filler = Path.Combine(drive.Root, "filler");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        void Fill() { if (File.Exists(filler)) return; using var f = File.Create(filler); f.SetLength(new DriveInfo(drive.Letter).AvailableFreeSpace - (8 << 20)); }
        Assert.ThrowsAny<IOException>(() => FolderMover.Move(Source, target, default, new AtOnce(_ => Fill())));
        Assert.False(Directory.Exists(target) || Directory.Exists(target + FolderMover.PartialSuffix));
        Assert.Equal(60, Directory.GetFiles(Source).Length);
        File.Delete(filler);
        FolderMover.Move(Source, target, default);
        Assert.Equal(60, Directory.GetFiles(target).Length);
    }

    // ---- the copy of a drive ----
    private sealed class Whole(byte[] data) : ICopySource
    {
        public long Length => data.Length;
        public long BadBytes => 0;
        public void Read(long offset, Span<byte> buffer) => data.AsSpan((int)offset, buffer.Length).CopyTo(buffer);
        public bool Closely { get; set; }
        public IReadOnlyList<(long From, long To)> Dead => [];
        public IReadOnlyList<(long From, long To)> Skipped => [];
        public void Assume(IEnumerable<(long From, long To)> dead) { }
        public IReadOnlyList<(long From, long To)> TakeBack() => [];
        public void MakeSure() { }
        public void Dispose() { }
    }

    /// <summary>The new copy has its full length at once. Ended by force before its first note, it was found next to the old one, and that was believed after all.</summary>
    [Fact]
    public void A_stale_note_is_not_believed_after_Volt_was_ended_by_force_either()
    {
        using var dir = new TempDir();
        var data = new byte[33 << 20];
        new Random(9).NextBytes(data);
        string path = Path.Combine(dir.Path, "a.img"), later = Path.Combine(dir.Path, "later"), again = Path.Combine(later, "a.img");
        using (var stop = new CancellationTokenSource()) DriveImage.Copy(new Whole(data), path, p => { if (p.Done > 0.7) stop.Cancel(); }, stop.Token);
        File.Delete(path);
        Directory.CreateDirectory(later);
        // What lies on the drive in the first seconds of the new copy.
        DriveImage.Copy(new Whole(data), path, _ =>
        {
            if (File.Exists(again)) return;
            using (var from = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) using (var to = File.Create(again)) from.CopyTo(to);
            if (File.Exists(path + DriveImage.MapSuffix)) File.Copy(path + DriveImage.MapSuffix, again + DriveImage.MapSuffix);
        }, default);
        var r = DriveImage.Copy(new Whole(data), again, null, default);
        Assert.Null(r.Stopped);
        Assert.True(data.AsSpan().SequenceEqual(File.ReadAllBytes(r.Path)), "the copy is called complete and is not");
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CreateHardLinkW(string name, string existing, IntPtr security);
}
