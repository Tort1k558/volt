using Volt.Windows.Inventory;
using Volt.Windows.Space;

namespace Volt.Tests;

public sealed class DiskUsageTests
{
    private static void FileOfSize(string path, long size, DateTime date)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var stream = File.Create(path)) stream.SetLength(size);
        File.SetCreationTimeUtc(path, date);
        File.SetLastWriteTimeUtc(path, date);
        File.SetLastAccessTimeUtc(path, date);
    }

    [Fact]
    public void Nested_folders_form_a_tree_and_every_level_adds_up()
    {
        using var temp = new TempDir();
        var now = DateTime.UtcNow;
        FileOfSize(Path.Combine(temp.Path, "big", "inner", "a.bin"), 35 * DiskUsage.MiB, now);
        FileOfSize(Path.Combine(temp.Path, "big", "b.bin"), 5 * DiskUsage.MiB, now);
        FileOfSize(Path.Combine(temp.Path, "big", "tiny.txt"), 512, now);
        FileOfSize(Path.Combine(temp.Path, "small", "c.txt"), 100, now);
        FileOfSize(Path.Combine(temp.Path, "d.bin"), 4 * DiskUsage.MiB, now);

        var report = DiskUsage.Scan(temp.Path, default);
        Assert.Equal(5, report.Totals.Files);
        Assert.Equal(report.Totals.Bytes, report.Root.Bytes);
        // The 35 MB folder is inside the 40 MB one, not next to it.
        Assert.Equal(["big", "d.bin"], report.Root.Children.Select(c => c.Name));
        var big = report.Root.Children[0];
        Assert.Equal(["inner", "b.bin"], big.Children.Select(c => c.Name));
        Assert.InRange(big.Bytes, 40 * DiskUsage.MiB, 40 * DiskUsage.MiB + 8192); // the small file takes a part of the table or one cluster
        Assert.Equal(Path.Combine(temp.Path, "big", "inner", "a.bin"), big.Children[0].Children[0].Path);
        foreach (var node in report.Root.Descendants().Append(report.Root).Where(n => n.Folder))
            Assert.Equal(node.Bytes, node.Children.Sum(c => c.Bytes) + node.SmallBytes);
        Assert.Equal("a.bin", report.LargestFiles(DiskUsage.MiB)[0].Name);
    }

    [Fact]
    public void Unused_lists_only_the_topmost_folder_of_a_branch()
    {
        using var temp = new TempDir();
        var old = DateTime.UtcNow.AddDays(-185);
        FileOfSize(Path.Combine(temp.Path, "archive", "deep", "old.bin"), 2 * DiskUsage.MiB, old);
        FileOfSize(Path.Combine(temp.Path, "mixed", "old", "x.bin"), 3 * DiskUsage.MiB, old);
        FileOfSize(Path.Combine(temp.Path, "mixed", "fresh.txt"), 12, DateTime.UtcNow);
        var report = DiskUsage.Scan(temp.Path, default);
        Assert.Equal(["old", "archive"], report.Unused(180, 1).Select(n => n.Name));
        Assert.Empty(report.Unused(365, 1));
        Assert.Single(report.Unused(90, 3 * DiskUsage.MiB));
    }

    [Fact]
    public void Links_are_not_followed()
    {
        using var temp = new TempDir();
        using var other = new TempDir();
        FileOfSize(Path.Combine(other.Path, "x.bin"), 2 * DiskUsage.MiB, DateTime.UtcNow);
        FolderMover.CreateJunction(Path.Combine(temp.Path, "link"), other.Path);
        var report = DiskUsage.Scan(temp.Path, default);
        Assert.Equal(0, report.Totals.Bytes);
        Assert.Equal(1, report.Totals.Skipped);
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLink(string link, string file, IntPtr security);

    [Fact]
    public void A_file_with_several_names_is_counted_once()
    {
        using var temp = new TempDir();
        string file = Path.Combine(temp.Path, "a", "one.bin");
        FileOfSize(file, 3 * DiskUsage.MiB, DateTime.UtcNow);
        FileOfSize(Path.Combine(temp.Path, "b", "own.bin"), 2 * DiskUsage.MiB, DateTime.UtcNow);
        Assert.True(CreateHardLink(Path.Combine(temp.Path, "b", "two.bin"), file, 0) && CreateHardLink(Path.Combine(temp.Path, "three.bin"), file, 0));
        var report = DiskUsage.Scan(temp.Path, default);
        Assert.Equal((2L, 5 * DiskUsage.MiB), (report.Totals.Files, report.Totals.Bytes));
    }

    /// <summary>Images of virtual machines and unfinished downloads look much larger than they are, and the list of a folder may call them empty.</summary>
    [Fact]
    public void A_file_with_holes_counts_with_what_it_takes()
    {
        string root = Directory.CreateTempSubdirectory("volt-holes").FullName, file = Path.Combine(root, "disk.img");
        try
        {
            File.WriteAllBytes(file, []);
            using (var tool = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("fsutil.exe", $"sparse setflag \"{file}\"") { CreateNoWindow = true, UseShellExecute = false })!) { tool.WaitForExit(); Assert.Equal(0, tool.ExitCode); }
            using (var s = File.OpenWrite(file))
            {
                s.SetLength(300L << 20);
                var data = new byte[2 << 20];
                new Random(1).NextBytes(data);
                s.Position = 100L << 20;
                s.Write(data);
                s.Flush(flushToDisk: true); // until then the file really takes nothing
            }
            var report = DiskUsage.Scan(root, default);
            Assert.InRange(report.Totals.Bytes, 2L << 20, 4L << 20);
            Assert.Equal("disk.img", Assert.Single(report.Root.Children).Name);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Small_files_take_whole_clusters()
    {
        using var temp = new TempDir();
        for (int i = 0; i < 300; i++) File.WriteAllBytes(Path.Combine(temp.Path, $"{i}.txt"), new byte[1500]);
        long bytes = DiskUsage.Scan(temp.Path, default).Totals.Bytes;
        Assert.True(bytes >= 300 * 4096, $"{bytes}");
    }

    [Fact]
    public void A_folder_name_longer_than_usual_is_read()
    {
        using var temp = new TempDir();
        string deep = temp.Path;
        for (int i = 0; i < 6; i++) deep = Path.Combine(deep, new string((char)('a' + i), 60));
        FileOfSize(Path.Combine(deep, "x.bin"), 2 * DiskUsage.MiB, DateTime.UtcNow);
        Assert.Equal((1L, 0), (DiskUsage.Scan(temp.Path, default).Totals.Files, DiskUsage.Scan(temp.Path, default).Totals.Skipped));
    }

    [Fact]
    public void Cancellation_does_not_publish_a_partial_report()
    {
        using var temp = new TempDir();
        Assert.Throws<OperationCanceledException>(() => DiskUsage.Scan(temp.Path, new CancellationToken(true)));
        for (int i = 0; i < 20; i++) FileOfSize(Path.Combine(temp.Path, $"f{i}", "g", "a.txt"), 10, DateTime.UtcNow);
        using var source = new CancellationTokenSource();
        source.CancelAfter(0);
        try { DiskUsage.Scan(temp.Path, source.Token); }
        catch (OperationCanceledException) { /* never an AggregateException from the parallel part */ }
    }
}

public sealed class FolderMoverTests : IDisposable
{
    private readonly TempDir _temp = new();
    private string Source => Path.Combine(_temp.Path, "models");
    private string Target => Path.Combine(_temp.Path, "other", "models");

    public FolderMoverTests()
    {
        FolderMover.AllowSameDrive = true;
        Directory.CreateDirectory(Path.Combine(Source, "sub", "empty"));
        Directory.CreateDirectory(Path.GetDirectoryName(Target)!);
        File.WriteAllText(Path.Combine(Source, "a.txt"), "alpha");
        File.WriteAllBytes(Path.Combine(Source, "sub", "b.bin"), Enumerable.Range(0, 3_000_000).Select(i => (byte)(i * 7)).ToArray());
        File.WriteAllText(Path.Combine(Source, "zero.txt"), "");
        File.SetAttributes(Path.Combine(Source, "a.txt"), FileAttributes.ReadOnly);
    }

    public void Dispose()
    {
        foreach (var f in Directory.EnumerateFiles(_temp.Path, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
        if (FolderMover.IsLink(Source)) Directory.Delete(Source);
        _temp.Dispose();
    }

    private void AssertOriginalIntact()
    {
        Assert.False(FolderMover.IsLink(Source));
        Assert.Equal("alpha", File.ReadAllText(Path.Combine(Source, "a.txt")));
        Assert.Equal(3_000_000, new FileInfo(Path.Combine(Source, "sub", "b.bin")).Length);
        Assert.False(Directory.Exists(Target));
        Assert.False(Directory.Exists(Target + FolderMover.PartialSuffix));
        Assert.False(Directory.Exists(Source + FolderMover.OldSuffix));
    }

    [Fact]
    public void Moves_leaves_a_working_link_and_brings_everything_back()
    {
        var written = File.GetLastWriteTimeUtc(Path.Combine(Source, "sub", "b.bin"));
        var result = FolderMover.Move(Source, Target, default);
        Assert.Null(result.Leftover);
        Assert.True(FolderMover.IsLink(Source));
        Assert.Equal("alpha", File.ReadAllText(Path.Combine(Source, "a.txt"))); // through the link
        Assert.True(File.GetAttributes(Path.Combine(Target, "a.txt")).HasFlag(FileAttributes.ReadOnly));
        Assert.Equal(written, File.GetLastWriteTimeUtc(Path.Combine(Target, "sub", "b.bin")));
        Assert.True(Directory.Exists(Path.Combine(Target, "sub", "empty")));
        Assert.False(Directory.Exists(Source + FolderMover.OldSuffix));
        Assert.True(FolderMover.Recover(Source, Target));

        Assert.Null(FolderMover.Restore(Source, Target, default).Leftover);
        AssertOriginalIntact();
        Assert.False(FolderMover.Recover(Source, Target));
    }

    [Fact]
    public void Cancelling_leaves_the_original_untouched()
    {
        foreach (string phase in new[] { "copy", "verify" })
        {
            using var source = new CancellationTokenSource();
            var progress = new Stop(p => { if (p.Phase == phase) source.Cancel(); });
            // Reports are throttled, so the end of the copy phase is the reliable moment; both must be safe.
            try { FolderMover.Move(Source, Target, source.Token, progress); }
            catch (OperationCanceledException) { AssertOriginalIntact(); continue; }
            FolderMover.Restore(Source, Target, default);
        }
        AssertOriginalIntact();
    }

    private sealed class Stop(Action<MoveProgress> action) : IProgress<MoveProgress> { public void Report(MoveProgress value) => action(value); }

    [Fact]
    public void A_folder_in_use_is_refused_before_copying()
    {
        using (File.Open(Path.Combine(Source, "sub", "b.bin"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Equal("busy", Assert.Throws<MoveException>(() => FolderMover.Move(Source, Target, default)).Key);
        AssertOriginalIntact();
    }

    /// <summary>What a virus scanner does: it opens a file for a moment and thereby blocks renaming the folder.</summary>
    private static Task Hold(string file, int ms)
    {
        var handle = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        // A thread of its own: on a busy build server a pooled task may start seconds too late.
        var released = new TaskCompletionSource();
        new Thread(() => { Thread.Sleep(ms); handle.Dispose(); released.SetResult(); }) { IsBackground = true, Priority = ThreadPriority.AboveNormal }.Start();
        return released.Task;
    }

    [Fact]
    public async Task A_scanner_that_looks_in_for_a_moment_does_not_stop_the_move()
    {
        var before = Hold(Path.Combine(Source, "sub", "b.bin"), 600);
        FolderMover.Move(Source, Target, default);
        await before;
        Assert.True(FolderMover.IsLink(Source));
    }

    [Fact]
    public async Task A_scanner_on_the_new_copy_does_not_throw_the_copy_away()
    {
        Task? held = null;
        var progress = new Stop(p => { if (p.Phase == "copy" && p.Done == p.Total) held ??= Hold(Path.Combine(Target + FolderMover.PartialSuffix, "sub", "b.bin"), 1500); });
        FolderMover.Move(Source, Target, default, progress);
        Assert.NotNull(held);
        await held;
        Assert.True(FolderMover.IsLink(Source));
        Assert.Equal("alpha", File.ReadAllText(Path.Combine(Source, "a.txt")));
    }

    [Fact]
    public void Links_inside_and_system_folders_are_refused()
    {
        string link = Path.Combine(Source, "link");
        FolderMover.CreateJunction(link, _temp.Path);
        Assert.Equal("links", Assert.Throws<MoveException>(() => FolderMover.Move(Source, Target, default)).Key);
        Directory.Delete(link);
        foreach (string path in new[] { @"C:\", Environment.GetFolderPath(Environment.SpecialFolder.Windows), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                     Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Common Files") })
            Assert.Equal("system", Assert.Throws<MoveException>(() => FolderMover.Move(path, Target, default)).Key);
        FolderMover.AllowSameDrive = false;
        Assert.Equal("sameDrive", Assert.Throws<MoveException>(() => FolderMover.Move(Source, Target, default)).Key);
        AssertOriginalIntact();
    }

    [Fact]
    public void A_folder_in_the_cloud_is_not_replaced_by_a_link()
    {
        string? before = Environment.GetEnvironmentVariable("OneDriveCommercial");
        try
        {
            foreach (string cloud in new[] { _temp.Path, Source, Path.Combine(Source, "sub") }) // around it, itself, inside it
            {
                Environment.SetEnvironmentVariable("OneDriveCommercial", cloud);
                Assert.Equal("cloud", Assert.Throws<MoveException>(() => FolderMover.Move(Source, Target, default)).Key);
            }
            Environment.SetEnvironmentVariable("OneDriveCommercial", Source + "2"); // only the name begins alike
            FolderMover.Move(Source, Target, default);
        }
        finally { Environment.SetEnvironmentVariable("OneDriveCommercial", before); }
        Assert.True(FolderMover.IsLink(Source));
    }

    [Fact]
    public void An_interrupted_move_is_undone()
    {
        // Power loss between "rename the original" and "create the link".
        Directory.Move(Source, Source + FolderMover.OldSuffix);
        Directory.CreateDirectory(Target + FolderMover.PartialSuffix);
        Assert.False(FolderMover.Recover(Source, Target));
        AssertOriginalIntact();
    }

    [Theory]
    [InlineData("14.75GB", 14_750_000_000)]
    [InlineData("647.2kB (3%)", 647_200L)]
    [InlineData("0B", 0L)]
    [InlineData("n/a", null)]
    public void Docker_sizes_are_parsed(string text, long? expected) => Assert.Equal(expected, VirtualDisk.ParseSize(text));

    [Fact]
    public void Steam_libraries_are_parsed() =>
        Assert.Equal([@"C:\Program Files (x86)\Steam", @"D:\Games"], SpaceAdvisor.ParseLibraries("""
            "libraryfolders" { "0" { "path"  "C:\\Program Files (x86)\\Steam" "label" "" } "1" { "path" "D:\\Games" } }
            """));

    [Fact]
    public void Earlier_scans_that_held_lengths_are_removed_and_nothing_else()
    {
        using var temp = new TempDir();
        foreach (string name in new[] { "space-Ct-20261201-100000.gz", "space-Cf-20261201-100000.gz", "space-Dg-20261201-100000.gz", "other.gz" }) File.WriteAllText(Path.Combine(temp.Path, name), "");
        var history = new Volt.Windows.Space.SpaceHistory(temp.Path);
        history.Save(new SpaceReport(new(0, 0, 0), new SpaceNode { Name = @"C:\", Folder = true }, new DateTime(2026, 12, 23, 6, 0, 0, DateTimeKind.Utc)));
        Assert.Equal(["other.gz", "space-Cg-20261223-060000.gz", "space-Dg-20261201-100000.gz"], Directory.GetFiles(temp.Path).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal));
    }
}
