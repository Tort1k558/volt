using System.Runtime.CompilerServices;
using Volt.Bench;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.ViewModels;
using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>Real file systems on virtual drives.</summary>
[Collection("virtual drives")] // one after the other: they see each other's drives come and go
public class MarkDistanceTests(Xunit.Abstractions.ITestOutputHelper output)
{
    /// <summary>Only at distances of a power of two does a mark that lands in front hit another one. One drive, formatted anew for each size.</summary>
    [Fact]
    [Trait(VirtualDrive.Trait, VirtualDrive.Drives)]
    public void Marks_stand_at_equal_distances_whatever_the_size_of_a_cluster()
    {
        if (!VirtualDrive.Here) return;
        using var drive = new VirtualDrive("NOPQRS", "vhdx", output.WriteLine);
        drive.Create(5000, "expandable", system: null);
        foreach (var (system, cluster) in new[] { ("exfat", "128K"), ("exfat", "2M"), ("exfat", "32M"), ("fat32", "4096") })
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            drive.Format(system, cluster);
            double formatted = clock.Elapsed.TotalSeconds;
            List<long> places = [];
            var r = RealCapacity.Run(drive.Root, between: marks => places.AddRange(marks.Select(m => m.Place)));
            output.WriteLine($"MARKS {system} {cluster}: formatted in {formatted:0.0} s, checked in {clock.Elapsed.TotalSeconds - formatted:0.0} s, {places.Count} marks, {places.SkipLast(1).Count(p => p < 200L << 20)} in the first 200 MB at {string.Join(" ", places.TakeWhile(p => p < 200L << 20).Select(p => $"{p / 1048576.0:0.##}"))}");
            string which = $"{system} {cluster}";
            Assert.True(r.Verdict == "ok", $"{which}: {r.Verdict}");
            // In the seconds after formatting Windows lays files of its own in front and pushes the first marks aside. What counts is that the
            // others hit each other, so they are measured by where most of them stand and not by the first one.
            long step = places.Zip(places.Skip(1), (a, b) => b - a).GroupBy(g => g).MaxBy(g => g.Count())!.Key;
            Assert.True(step > 0 && (step & (step - 1)) == 0, $"{which}: {step} bytes from mark to mark");
            // Clusters that are in use already push some of them aside. By less than half a mark they still hit each other. The last one
            // stands at the end, wherever that is.
            long usual = places.GroupBy(p => p % step).MaxBy(g => g.Count())!.Key;
            int aside = places.SkipLast(1).Count(p => Math.Abs((p - usual + step / 2) % step - step / 2) > RealCapacity.Mark / 2);
            Assert.True(aside <= places.Count / 20, $"{which}: {aside} of {places.Count} aside");
            Assert.True(places.Count > 8, which);
            Assert.True(places[^1] > 4500L << 20, which);
            Assert.False(Directory.Exists(Path.Combine(drive.Root, RealCapacity.Folder)), which);
        }
    }

    /// <summary>Pulled out while a test writes, connected again: the file is told of, found and deleted, and nothing else.</summary>
    [Theory]
    [Trait(VirtualDrive.Trait, VirtualDrive.Drives)]
    [InlineData("exfat", true)]
    [InlineData("ntfs", true)]
    [InlineData("ntfs", false)]
    public async Task What_a_test_leaves_on_a_drive_that_is_pulled_out_can_be_deleted(string system, bool longTest)
    {
        if (!VirtualDrive.Here) return;
        using var drive = new VirtualDrive("NOPQRS", "vhdx", output.WriteLine);
        string folder = $@"{drive.Letter}\{DiskSpeed.Folder}", foreign = Path.Combine(folder, "volt-diskspeed-mine.tmp");
        drive.Create(9000, "expandable", system);
        Directory.CreateDirectory(folder);
        File.WriteAllText(foreign, "mine");
        var page = new DiskSpeedViewModel((MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel)));
        page.Drive = new(drive.Letter, "Stick", "USB", "", 8L << 30) { Stick = true, FileSystem = system == "exfat" ? "exFAT" : "NTFS" };
        var test = longTest ? page.WriteLongAsync() : page.StartAsync();
        for (int i = 0; i < 600 && Directory.GetFiles(folder).Length < 2; i++) await Task.Delay(20);
        await Task.Delay(300); // it has to be writing, not only to have made its file
        drive.Detach();
        await test.WaitAsync(TimeSpan.FromSeconds(120));
        output.WriteLine("PULLED " + page.Status);
        Assert.Contains("GB", page.Status);
        Assert.StartsWith(Loc.T("ds.lost.file").Split('{')[0], page.Status);
        Assert.False(page.HasLeftTest);

        drive.Attach();
        await page.LoadAsync(quiet: true);
        output.WriteLine("BACK " + page.LeftTestText);
        Assert.Equal(drive.Letter, page.Drive!.Letter);
        Assert.True(page.HasLeftTest);
        Assert.InRange(DiskSpeed.LeftBehind(folder), 1L << 30, 5L << 30);
        await page.CleanTestAsync();
        Assert.False(page.HasLeftTest);
        Assert.Equal([foreign], Directory.GetFiles(folder));
    }
}
