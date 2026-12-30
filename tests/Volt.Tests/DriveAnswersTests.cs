using System.Runtime.CompilerServices;
using Microsoft.Win32.SafeHandles;
using Volt.Bench;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.ViewModels;
using Volt.Windows.Inventory;
using Found = Volt.Windows.Inventory.FilesInPlace.Found;

namespace Volt.Tests;

/// <summary>Found in a review: answers about drives that would have cost somebody data or money.</summary>
public class DriveAnswersTests
{
    private const long Gb = 1L << 30;

    // ---- is it as large as it says? ----
    /// <summary>A worn stick that stops answering in the middle fails everywhere from then on, although Windows still shows it. It was called forged.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)] // no error, only nonsense
    public void A_drive_that_stops_answering_is_broken_and_not_forged(bool error)
    {
        var places = Enumerable.Range(0, 40).Select(i => i * Gb).ToList();
        var held = new Dictionary<int, byte[]>();
        int reads = 0;
        var r = RealCapacity.Check(places, 40 * Gb, (i, d) => held[i] = d.ToArray(), (i, d) =>
        {
            if (++reads <= 12) held[i].CopyTo(d);
            else if (error) throw new IOException("I/O error");
        }, null, default, there: () => true);
        Assert.Equal(("broken", 28), (r.Verdict, r.Failed));
    }

    [Fact]
    public void Files_that_are_spoiled_everywhere_are_not_called_intact()
    {
        List<FilesInPlace.Seen> Files(int count, Func<int, Found> what) => [.. Enumerable.Range(0, count).Select(i => new FilesInPlace.Seen(i * Gb, what(i)))];
        // Scrambled by a program or by ransomware: that says nothing about the size.
        Assert.Null(FilesInPlace.Conclude(Files(60, _ => Found.Wrong), 1024 * Gb));
        Assert.Null(FilesInPlace.Conclude(Files(60, i => i % 3 == 0 ? Found.Good : Found.Wrong), 1024 * Gb));
        Assert.Equal("seen-ok", FilesInPlace.Conclude(Files(60, i => i % 10 == 0 ? Found.Wrong : Found.Good), 1024 * Gb)!.Verdict);
    }

    [Fact]
    public void The_clean_up_follows_no_link_and_leaves_a_running_check_alone()
    {
        using TempDir stick = new(), other = new();
        string mine = Path.Combine(other.Path, "00000.tmp"), folder = Path.Combine(stick.Path, RealCapacity.Folder);
        File.WriteAllText(mine, "somebody's");
        using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{folder}\" \"{other.Path}\"") { CreateNoWindow = true, UseShellExecute = false })!) p.WaitForExit();
        Assert.True(Directory.Exists(folder));
        RealCapacity.CleanUp(stick.Path);
        Assert.Equal("somebody's", File.ReadAllText(mine));
        if (Directory.Exists(folder)) Directory.Delete(folder);

        Directory.CreateDirectory(folder);
        using (SafeFileHandle running = File.OpenHandle(Path.Combine(folder, "00000.tmp"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, FileOptions.DeleteOnClose))
        {
            Assert.ThrowsAny<IOException>(() => RealCapacity.CleanUp(stick.Path));
            Assert.False(running.IsClosed);
        }
    }

    // ---- does it get worse? ----
    private static readonly DateTime Start = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
    private static DiskDetail Disk(long hours, params (int Id, long Raw)[] smart) => new()
    {
        Model = "Disk", MediaType = "HDD", Interface = "SATA", Health = "healthy", SizeBytes = 1L << 40, PowerOnHours = hours, ReliabilityAvailable = true,
        Smart = [.. smart.Select(a => new SmartAttribute(a.Id, DiskDetails.AttributeName(a.Id), 100, 100, 10, a.Raw))],
    };
    private static DiskVerdict On(List<DriveRecord> known, int day, params (int Id, long Raw)[] smart)
    {
        var d = Disk(20000 + day * 8, smart);
        DriveMemory.Note([d], known, Start.AddDays(day));
        return DiskVerdict.Of(d);
    }

    /// <summary>A reading that brings only half of the counters (another program at the drive, no rights) made the last month look calm.</summary>
    [Fact]
    public void Growth_is_not_lost_when_one_reading_was_incomplete()
    {
        List<DriveRecord> known = [];
        On(known, 0, (5, 8), (187, 0));
        On(known, 20, (187, 0));
        var v = On(known, 60, (5, 24), (187, 0));
        Assert.Equal(("growing", false), (v.Act, v.Settled));
    }

    [Fact]
    public void A_counter_seen_for_the_first_time_is_not_an_old_one()
    {
        List<DriveRecord> known = [];
        On(known, 0, (187, 0));
        Assert.Equal("watch", On(known, 60, (5, 24), (187, 0)).Act);
    }

    /// <summary>Bought together, one failed and was exchanged for the other: nearly the same hours, but what is on its counters is news.</summary>
    [Fact]
    public void An_equal_drive_with_fewer_errors_is_another_drive()
    {
        List<DriveRecord> known = [];
        On(known, 0, (5, 100));
        Assert.Equal("watch", On(known, 60, (5, 9)).Act);
        Assert.Equal("growing", On(known, 65, (5, 12)).Act);
    }

    /// <summary>Waiting sectors may come and go; when they come back within the month, the drive is not calm.</summary>
    [Fact]
    public void What_went_down_and_up_again_has_grown()
    {
        List<DriveRecord> known = [];
        On(known, 0, (197, 8));
        On(known, 45, (197, 0));
        Assert.Equal("growing", On(known, 50, (197, 8)).Act);
    }

    [Fact]
    public void A_clock_that_jumps_calms_nobody()
    {
        List<DriveRecord> known = [];
        On(known, 0, (5, 8));
        var d = Disk(20010, (5, 8));
        DriveMemory.Note([d], known, new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc)); // an empty battery on the board
        Assert.Equal("watch", DiskVerdict.Of(d).Act);
        Assert.Equal("growing", On(known, 5, (5, 30)).Act);
    }

    /// <summary>A drive that counts minutes instead of hours fits no record, and each reading made a new one.</summary>
    [Fact]
    public void The_memory_does_not_grow_without_end()
    {
        List<DriveRecord> known = [];
        for (int day = 0; day < 400; day++) DriveMemory.Note([Disk(20000 + day * 480L * 60, (5, 0))], known, Start.AddDays(day));
        Assert.InRange(known.Count, 1, 100);
    }

    [Theory]
    [InlineData("[null]")]
    [InlineData("""[{"Model":"Disk","Size":1099511627776,"Notes":null}]""")]
    [InlineData("""[{"Model":"Disk","Size":1099511627776,"LastUtc":"2026-06-01T00:00:00Z","LastHours":1,"Notes":[null,{"Utc":"2026-06-01T00:00:00Z","Hours":1,"Counts":null}]}]""")]
    public void A_damaged_memory_does_not_take_the_page_of_drives_with_it(string text) => WithFile(file =>
    {
        File.WriteAllText(file, text);
        var d = Disk(20000, (5, 8));
        DriveMemory.Note([d]);
        Assert.Equal("watch", DiskVerdict.Of(d).Act);
    });

    /// <summary>A scanner or a second Volt has the file open for a moment: what was remembered for months must not be written over.</summary>
    [Fact]
    public void A_memory_that_cannot_be_read_now_is_kept() => WithFile(file =>
    {
        DriveMemory.Note([Disk(20000, (5, 8))]);
        string before = File.ReadAllText(file);
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Delete)) DriveMemory.Note([Disk(20001, (5, 24))]);
        Assert.Equal(before, File.ReadAllText(file));
    });

    private static void WithFile(Action<string> test)
    {
        using var dir = new TempDir();
        try { test(DriveMemory.StateFile = Path.Combine(dir.Path, "drives.json")); }
        finally { DriveMemory.StateFile = null; }
    }

    /// <summary>Behind many USB adapters Windows tells the hours and not one error counter.</summary>
    [Fact]
    public void Nothing_to_do_is_said_only_when_errors_were_looked_at()
    {
        var card = new DiskCard(new() { Model = "USB HDD", Interface = "USB", MediaType = "HDD", Health = "healthy", ReliabilityAvailable = true, PowerOnHours = 31000 }, elevated: true);
        Assert.NotEqual(Loc.T("disk.act.none"), card.Act);
        Assert.Equal("none", DiskVerdict.Of(new() { Health = "healthy", ReliabilityAvailable = true, ReadErrorsUncorrected = 0 }).Act);
        Assert.Equal("", DiskVerdict.Of(new() { Health = "healthy", ReliabilityAvailable = true, ReadErrorsUncorrected = 0, WriteErrorsUncorrected = 7 }).Act);
    }

    /// <summary>Who only reads files sees that they are spoiled and not why: a game that scrambles its pictures looks the same.</summary>
    [Fact]
    public void Reading_files_accuses_nobody_of_forgery()
    {
        var page = Page();
        page.ShowStick(seen: true);
        Assert.Equal("warn", page.CapacityKind);
        Assert.Contains("1791", page.CapacityTitle);
        Assert.Contains("1840", page.CapacityTitle);
        foreach (string language in new[] { "en", "ru" })
        {
            var texts = Volt.Core.Localization.Localizer.Load(language);
            Assert.DoesNotMatch("(?i)forge|поддел", texts["ds.size.seen-forged"]);
            Assert.Contains("exFAT", texts["ds.size.seen-forged.text"]);
        }
        page.ShowStick();
        Assert.Equal("bad", page.CapacityKind); // the marks do know
    }

    // ---- what a test has left behind ----
    private const string Left = "volt-diskspeed-0123456789abcdef0123456789abcdef.tmp";
    private static DiskSpeedViewModel Page(string? temp = null)
    {
        var main = (MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel));
        return temp is null ? new(main) : new(main) { Temp = temp };
    }

    /// <summary>The PC lost its power during a test on the system drive: its file lies among the temporary ones.</summary>
    [Fact]
    public async Task A_test_file_among_the_temporary_ones_is_found_and_only_that_is_deleted()
    {
        using var temp = new TempDir();
        string[] foreign = ["volt-diskspeed-old.tmp", "volt-diskspeed-0123456789abcdef0123456789abcdeg.tmp", "volt-diskspeed-FEDCBA9876543210FEDCBA9876543210.tmp", "my " + Left, Left + ".bak", "volt-diskspeed-0123456789abcdef0123456789abcdef0.tmp"];
        foreach (string f in foreign) File.WriteAllText(Path.Combine(temp.Path, f), "mine");
        string file = Path.Combine(temp.Path, Left), running = Path.Combine(temp.Path, Left.Replace('0', '1')), inside = Directory.CreateDirectory(Path.Combine(temp.Path, "folder")).FullName;
        File.WriteAllBytes(file, new byte[5000]);
        File.WriteAllBytes(Path.Combine(inside, Left), new byte[10]);
        // Another Volt is measuring: its file is a minute old and in use.
        using (new FileStream(running, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
        {
            var page = Page(temp.Path);
            page.Drive = new(temp.Path[..2], "SSD", "NVMe", "SSD", 100 * Gb);
            await page.LookForLeftAsync();
            Assert.True(page.HasLeftTest);
            Assert.Equal(5000, DiskSpeed.LeftBehind(temp.Path));
            await page.CleanTestAsync();
            Assert.False(page.HasLeftTest);
            Assert.Equal(Loc.T("ds.left.deleted"), page.Status);
            Assert.False(File.Exists(file));
            Assert.True(File.Exists(running));
        }
        Assert.All(foreign, f => Assert.True(File.Exists(Path.Combine(temp.Path, f)), f));
        Assert.True(File.Exists(Path.Combine(inside, Left)));
    }

    /// <summary>Choosing a drive and opening the page look at the same time, and each took the other for a running test.</summary>
    [Fact]
    public void Looks_at_the_same_moment_do_not_hide_the_file_from_each_other()
    {
        using var temp = new TempDir();
        File.WriteAllBytes(Path.Combine(temp.Path, Left), new byte[700]);
        var seen = new long[200];
        Parallel.For(0, seen.Length, i => seen[i] = DiskSpeed.LeftBehind(temp.Path));
        Assert.All(seen, s => Assert.Equal(700, s));
    }

    [Fact]
    public void No_link_is_followed_to_a_test_file()
    {
        using TempDir drive = new(), other = new();
        string mine = Path.Combine(other.Path, Left), folder = Path.Combine(drive.Path, DiskSpeed.Folder);
        File.WriteAllText(mine, "somebody's");
        using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{folder}\" \"{other.Path}\"") { CreateNoWindow = true, UseShellExecute = false })!) p.WaitForExit();
        Assert.True(Directory.Exists(folder));
        Assert.Equal(0, DiskSpeed.LeftBehind(folder));
        DiskSpeed.CleanUp(folder);
        Assert.Equal("somebody's", File.ReadAllText(mine));
        Directory.Delete(folder);
    }

    // ---- speed ----
    /// <summary>The stick was pulled out after the page had listed it: the button did nothing at all.</summary>
    [Fact]
    public async Task A_drive_that_is_gone_is_told()
    {
        string gone = "ZYXWV".First(c => !Directory.Exists($"{c}:\\")) + ":";
        foreach (bool longTest in new[] { true, false })
        {
            var page = new DiskSpeedViewModel((MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel))) { Drive = new(gone, "Stick", "USB", "", 100 * Gb) { Stick = true, FileSystem = "exFAT" } };
            await (longTest ? page.WriteLongAsync() : page.StartAsync());
            Assert.Equal(Loc.T("ds.lost"), page.Status);
            Assert.False(page.Running);
        }
    }

    [Theory]
    [InlineData("""{"StartedUtc":"2026-01-01T00:00:00Z","Results":null}""")]
    [InlineData("""{"StartedUtc":"2026-01-01T00:00:00Z","Results":[null]}""")]
    public void A_damaged_old_result_is_left_out(string json)
    {
        var old = System.Text.Json.JsonSerializer.Deserialize<BenchReport>(json)!;
        var now = new BenchReport { StartedUtc = Start, Results = [new() { Id = "x", Category = BenchCategory.Cpu, HigherIsBetter = true, Median = 5, Samples = [5] }] };
        (old.MethodVersion, old.LogicalProcessors, old.VectorBits) = (now.MethodVersion, now.LogicalProcessors, now.VectorBits);
        Assert.Equal("first", BenchCompare.Of(now, [old]).Key);
    }
}

/// <summary>Real file systems on virtual drives.</summary>
[Collection("virtual drives")] // one after the other: they see each other's drives come and go
public class MarkDistanceTests(Xunit.Abstractions.ITestOutputHelper output)
{
    /// <summary>Only at distances of a power of two does a mark that lands in front hit another one. On a virtual drive, on GitHub only.</summary>
    [Theory]
    [InlineData("exfat", "128K")]
    [InlineData("exfat", "2M")]
    [InlineData("exfat", "32M")]
    [InlineData("fat32", "4096")]
    public void Marks_stand_at_equal_distances_whatever_the_size_of_a_cluster(string system, string cluster)
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
        string file = Path.Combine(Path.GetTempPath(), $"volt-marks-{Guid.NewGuid():N}.vhdx"), script = file + ".txt", select = $"select vdisk file=\"{file}\"";
        string letter = "NOPQRS".First(c => !Directory.Exists($"{c}:\\")) + ":";
        void Run(string exe, string arguments)
        {
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
            string said = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            Assert.True(p.ExitCode == 0, said);
            Thread.Sleep(1500);
        }
        void Part(params string[] lines) { File.WriteAllLines(script, lines); Run("diskpart.exe", $"/s \"{script}\""); }
        try
        {
            Part($"create vdisk file=\"{file}\" maximum=5000 type=expandable", select, "attach vdisk", "create partition primary", "assign letter=" + letter[..1]);
            Run("cmd.exe", $"/c format {letter} /FS:{system} /A:{cluster} /Q /Y /V:MARKS");
            List<long> places = [];
            var r = RealCapacity.Run(letter + "\\", between: marks => places.AddRange(marks.Select(m => m.Place)));
            Assert.Equal("ok", r.Verdict);
            long step = places[1] - places[0];
            Assert.True(step > 0 && (step & (step - 1)) == 0, $"{step} bytes from mark to mark");
            // Clusters that are in use already push some of them aside. By less than half a mark they still hit each other. The last one
            // stands at the end, wherever that is.
            int aside = places.SkipLast(1).Count(p => ((p - places[0] + step / 2) % step - step / 2) is var off && Math.Abs(off) > RealCapacity.Mark / 2);
            Assert.InRange(aside, 0, places.Count / 20);
            Assert.True(places.Count > 8);
            Assert.True(places[^1] > 4500L << 20);
            Assert.False(Directory.Exists(Path.Combine(letter + "\\", RealCapacity.Folder)));
        }
        finally
        {
            try { Part(select, "detach vdisk"); File.Delete(file); File.Delete(script); }
            catch (Exception ex) { output.WriteLine(ex.Message); } // what went wrong before says more
        }
    }

    /// <summary>Pulled out while a test writes, connected again: the file is told of, found and deleted, and nothing else.</summary>
    [Theory]
    [InlineData("exfat", true)]
    [InlineData("ntfs", true)]
    [InlineData("ntfs", false)]
    public async Task What_a_test_leaves_on_a_drive_that_is_pulled_out_can_be_deleted(string system, bool longTest)
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
        string file = Path.Combine(Path.GetTempPath(), $"volt-pull-{Guid.NewGuid():N}.vhdx"), script = file + ".txt", select = $"select vdisk file=\"{file}\"";
        string letter = "NOPQRS".First(c => !Directory.Exists($"{c}:\\")) + ":", folder = $@"{letter}\{DiskSpeed.Folder}", foreign = Path.Combine(folder, "volt-diskspeed-mine.tmp");
        void Part(params string[] lines)
        {
            File.WriteAllLines(script, lines);
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("diskpart.exe", $"/s \"{script}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
            string said = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            Assert.True(p.ExitCode == 0, said);
        }
        try
        {
            Part($"create vdisk file=\"{file}\" maximum=9000 type=expandable", select, "attach vdisk", "create partition primary", $"format fs={system} quick", "assign letter=" + letter[..1]);
            await Task.Delay(1500);
            Directory.CreateDirectory(folder);
            File.WriteAllText(foreign, "mine");
            var page = new DiskSpeedViewModel((MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel)));
            page.Drive = new(letter, "Stick", "USB", "", 8L << 30) { Stick = true, FileSystem = system == "exfat" ? "exFAT" : "NTFS" };
            var test = longTest ? page.WriteLongAsync() : page.StartAsync();
            for (int i = 0; i < 600 && Directory.GetFiles(folder).Length < 2; i++) await Task.Delay(20);
            await Task.Delay(300);
            Part(select, "detach vdisk");
            await test.WaitAsync(TimeSpan.FromSeconds(120));
            output.WriteLine("PULLED " + page.Status);
            Assert.Contains("GB", page.Status);
            Assert.StartsWith(Loc.T("ds.lost.file").Split('{')[0], page.Status);
            Assert.False(page.HasLeftTest);

            Part(select, "attach vdisk");
            for (int i = 0; i < 100 && !Directory.Exists(folder); i++) await Task.Delay(100);
            await page.LoadAsync(quiet: true);
            output.WriteLine("BACK " + page.LeftTestText);
            Assert.Equal(letter, page.Drive!.Letter);
            Assert.True(page.HasLeftTest);
            Assert.InRange(DiskSpeed.LeftBehind(folder), 1L << 30, 5L << 30);
            await page.CleanTestAsync();
            Assert.False(page.HasLeftTest);
            Assert.Equal([foreign], Directory.GetFiles(folder));
        }
        finally
        {
            try { Part(select, "detach vdisk"); } catch (Exception ex) { output.WriteLine(ex.Message); }
            try { File.Delete(file); File.Delete(script); } catch (Exception ex) { output.WriteLine(ex.Message); }
        }
    }
}
