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
        SystemCleaner.Clean([Category]);
        Assert.False(File.Exists(data));
        Assert.False(Directory.Exists(Path.Combine(Root, "_MEI1234")));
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
}
