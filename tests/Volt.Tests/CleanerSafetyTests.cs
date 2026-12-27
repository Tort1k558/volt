using System.Diagnostics;
using Volt.Windows.Cleanup;

namespace Volt.Tests;

/// <summary>Things in a temporary folder that somebody still needs. Deleting too little is harmless, deleting too much is not.</summary>
public class CleanerSafetyTests : IDisposable
{
    private readonly TempDir _temp = new();
    private string Root => Path.Combine(_temp.Path, "Temp");
    private CleanCategory Category => new("test", [Root], MinAgeHours: 24);
    public void Dispose() => _temp.Dispose();

    private string Make(string name, double writtenDaysAgo, double createdDaysAgo)
    {
        string path = Path.Combine(Root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[100]);
        File.SetCreationTimeUtc(path, DateTime.UtcNow.AddDays(-createdDaysAgo));
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-writtenDaysAgo));
        return path;
    }

    [Fact]
    public void Freshly_unpacked_files_keep_their_old_dates_and_are_not_rubbish()
    {
        string unpacked = Make(@"setup\data.cab", writtenDaysAgo: 900, createdDaysAgo: 0), single = Make("report.docx", 900, 0), rubbish = Make("old.tmp", 5, 5);
        SystemCleaner.Clean([Category]);
        Assert.True(File.Exists(unpacked));
        Assert.True(File.Exists(single));
        Assert.False(File.Exists(rubbish));
    }

    [Fact]
    public void A_folder_somebody_still_writes_to_stays_whole()
    {
        string old = Make(@"tool\library.dat", 30, 30), log = Make(@"tool\today.log", 0, 30);
        Assert.Equal(0, SystemCleaner.Analyze([Category], elevated: false).Single().Files);
        SystemCleaner.Clean([Category]);
        Assert.True(File.Exists(old) && File.Exists(log));
    }

    [Fact]
    public void A_program_that_runs_from_the_folder_keeps_all_its_files()
    {
        string data = Make(@"_MEI1234\base.zip", 30, 30), exe = Make(@"_MEI1234\app.exe", 30, 30);
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), exe, overwrite: true);
        File.SetCreationTimeUtc(exe, DateTime.UtcNow.AddDays(-30));
        File.SetLastWriteTimeUtc(exe, DateTime.UtcNow.AddDays(-30));
        using var p = Process.Start(new ProcessStartInfo(exe, "-n 60 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!;
        try
        {
            SystemCleaner.Clean([Category]);
            Assert.True(File.Exists(data), "a file of a running program was deleted");
        }
        finally { p.Kill(); p.WaitForExit(); }
        Directory.SetCreationTimeUtc(Path.Combine(Root, "_MEI1234"), DateTime.UtcNow.AddDays(-30));
        // Windows or a virus scanner may hold the program for a moment after its end; until then it rightly stays.
        for (int i = 0; i < 50 && File.Exists(data); i++) { SystemCleaner.Clean([Category]); if (File.Exists(data)) Thread.Sleep(200); }
        Assert.False(File.Exists(data));
        Assert.False(Directory.Exists(Path.Combine(Root, "_MEI1234")));
    }

    /// <summary>Another program deleted a folder of a database server, which then did not start any more.</summary>
    [Fact]
    public void Folders_that_were_empty_before_and_the_one_for_programs_with_few_rights_stay()
    {
        string waiting = Path.Combine(Root, "server", "tmp"), low = Path.Combine(Root, "Low"), emptied = Path.GetDirectoryName(Make(@"rubbish\deep\old.tmp", 30, 30))!;
        Directory.CreateDirectory(waiting);
        Directory.CreateDirectory(Path.Combine(Root, "rubbish", "beside"));
        string inLow = Make(@"Low\old.tmp", 30, 30);
        foreach (string d in new[] { waiting, Path.GetDirectoryName(waiting)!, low, emptied, Path.GetDirectoryName(emptied)!, Path.Combine(Root, "rubbish", "beside") }) Directory.SetCreationTimeUtc(d, DateTime.UtcNow.AddDays(-30));
        SystemCleaner.Clean([Category]);
        Assert.True(Directory.Exists(waiting));
        Assert.True(Directory.Exists(low) && !File.Exists(inLow));
        Assert.False(Directory.Exists(Path.Combine(Root, "rubbish")));
        Assert.True(Directory.Exists(Root));
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern Microsoft.Win32.SafeHandles.SafeFileHandle OpenFolder(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    /// <summary>One such folder in Temp ended the whole analysis with an error.</summary>
    [Fact]
    public void A_folder_a_program_keeps_to_itself_is_left_alone_and_the_rest_is_cleaned()
    {
        string beside = Make(@"tool\library.dat", 30, 30), inside = Make(@"tool\locked\data.bin", 30, 30), rubbish = Make(@"old\rubbish.tmp", 30, 30);
        using (var hold = OpenFolder(Path.GetDirectoryName(inside)!, 0x80000000, 0, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero))
        {
            Assert.False(hold.IsInvalid);
            Assert.Equal(1, SystemCleaner.Analyze([Category], elevated: false).Single().Files);
            SystemCleaner.Clean([Category]);
        }
        Assert.True(File.Exists(beside) && File.Exists(inside)); // a program works in this folder
        Assert.False(File.Exists(rubbish));
        SystemCleaner.Clean([Category]);
        Assert.False(File.Exists(inside));
    }

    private static void Junction(string link, string target)
    {
        using var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"") { CreateNoWindow = true, UseShellExecute = false })!;
        p.WaitForExit();
        Assert.True(Directory.Exists(link));
    }

    /// <summary>The list is made first and worked off later; until then a name may lead somewhere else.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(24)]
    public void A_folder_exchanged_for_a_link_after_the_listing_leads_nowhere(double hours)
    {
        Make(@"app\data.bin", 30, 30);
        string elsewhere = Path.Combine(_temp.Path, "Documents"), precious = Path.Combine(elsewhere, "data.bin");
        Directory.CreateDirectory(elsewhere);
        File.WriteAllText(precious, "precious");
        var result = SystemCleaner.Clean([Category with { MinAgeHours = hours }], () =>
        {
            Directory.Move(Path.Combine(Root, "app"), Path.Combine(_temp.Path, "moved"));
            Junction(Path.Combine(Root, "app"), elsewhere);
        });
        Assert.True(File.Exists(precious), "a file outside the folder was deleted");
        Assert.Equal((0, 1), (result.Deleted, result.Skipped));
    }

    [Fact]
    public void A_temporary_folder_moved_to_another_place_by_a_link_above_it_is_still_cleaned()
    {
        string old = Make("old.tmp", 5, 5), link = Path.Combine(_temp.Path, "link");
        Junction(link, _temp.Path);
        SystemCleaner.Clean([Category with { Roots = [Path.Combine(link, "Temp")] }]);
        Assert.False(File.Exists(old));
    }

    [Fact]
    public void A_single_file_a_program_has_open_stays_even_if_the_program_would_allow_it()
    {
        string open = Make("open.tmp", 5, 5), readOnly = Make("readonly.tmp", 5, 5);
        File.SetAttributes(readOnly, FileAttributes.ReadOnly);
        using (new FileStream(open, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) SystemCleaner.Clean([Category]);
        Assert.True(File.Exists(open));
        Assert.False(File.Exists(readOnly));
        SystemCleaner.Clean([Category]);
        Assert.False(File.Exists(open));
    }

    [Fact]
    public void Very_long_paths_are_cleaned_as_well()
    {
        string file = Make(Path.Combine([.. Enumerable.Repeat(new string('d', 60), 6), "deep.tmp"]), 5, 5);
        Assert.True(file.Length > 300);
        Assert.Equal(1, SystemCleaner.Clean([Category]).Deleted);
        Assert.False(File.Exists(file));
    }

    [Fact]
    public void New_empty_folders_wait_for_their_files()
    {
        Directory.CreateDirectory(Path.Combine(Root, "just-created"));
        SystemCleaner.Clean([Category]);
        Assert.True(Directory.Exists(Path.Combine(Root, "just-created")));
    }

    [Fact]
    public void A_category_without_subfolders_leaves_them_alone()
    {
        Directory.CreateDirectory(Path.Combine(Root, "other"));
        Directory.SetCreationTimeUtc(Path.Combine(Root, "other"), DateTime.UtcNow.AddDays(-90));
        SystemCleaner.Clean([Category with { Recursive = false, MinAgeHours = 0 }]);
        Assert.True(Directory.Exists(Path.Combine(Root, "other")));
    }

    [Theory]
    [InlineData(@"C:\Users\x\AppData\Local\Temp\", true)]
    [InlineData(@"C:\Users\x\AppData\Local\Temp\2", true)]
    [InlineData(@"D:\TMP", true)]
    [InlineData(@"D:\", false)]
    [InlineData(@"C:\Users\x", false)]
    [InlineData(@"D:\Work\2024", false)]
    [InlineData("Temp", false)]
    public void Only_a_real_temporary_folder_is_cleaned(string path, bool ok) => Assert.Equal(ok, SystemCleaner.TempRoot(path) is not null);

    [Fact]
    public void Stopped_in_the_middle_it_tells_what_is_gone_and_leaves_the_rest()
    {
        string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "volt-stop-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(root);
        try
        {
            for (int i = 0; i < 400; i++) System.IO.File.WriteAllBytes(System.IO.Path.Combine(root, i + ".tmp"), new byte[10]);
            var category = new CleanCategory("t", [root]);
            using var before = new CancellationTokenSource();
            before.Cancel();
            var none = SystemCleaner.Clean([category], before.Token);
            Assert.True(none.Stopped);
            Assert.Equal((0, 400), (none.Deleted, System.IO.Directory.GetFiles(root).Length));

            // Stopped after the list has been made: nothing was deleted, and it does not throw.
            using var late = new CancellationTokenSource();
            var some = SystemCleaner.Clean([category], late.Cancel, late.Token);
            Assert.True(some.Stopped);
            Assert.Equal(400 - some.Deleted, System.IO.Directory.GetFiles(root).Length);

            var all = SystemCleaner.Clean([category]);
            Assert.False(all.Stopped);
            Assert.Empty(System.IO.Directory.GetFiles(root));
        }
        finally { System.IO.Directory.Delete(root, true); }
    }
}
