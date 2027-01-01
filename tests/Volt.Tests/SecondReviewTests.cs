using System.Windows.Input;
using Volt.Core.Sampling;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.Services;
using Volt.Desktop.ViewModels;
using Volt.Storage;
using Volt.Windows.Frames;
using Volt.Windows.Inventory;
using Volt.Windows.Sources;

namespace Volt.Tests;

/// <summary>Found in the second review before beta.33: warnings that got lost, or went to another drive.</summary>
public class SecondReviewTests
{
    private static HealthItem Of(string key, string name, int disk, params string[] more) => new("storage", key, HealthLevel.Warning, [name, .. more]) { Subject = $"disk:{disk}" };
    private static string[] Keys(IEnumerable<HealthItem> items) => [.. items.Select(i => i.Key)];
    private static DiskDetail Drive(bool counters, string health = "healthy", long size = 2000L << 30) =>
        new() { Model = "ASMT 2115", Interface = "USB", Health = health, MediaType = "HDD", DiskNumber = 1, SizeBytes = size, ReliabilityAvailable = true, PowerOnHours = 900, Smart = counters ? [new(197, "x", 100, 100, 0, 3)] : [] };

    private readonly Dictionary<string, (DiskDetail, DateTime)> _told = [];
    private List<HealthItem> Look(DiskDetail d)
    {
        DiskDetails.Remember([d], _ => "usb", DateTime.UtcNow, _told);
        var items = new List<HealthItem>();
        HealthCheck.Storage(items, [d]);
        return items;
    }

    /// <summary>First its counters are gone, then Windows calls it critical, then it says nothing at all any more.</summary>
    [Fact]
    public void What_a_silent_drive_has_told_last_counts_and_not_what_it_told_first()
    {
        Look(Drive(true));
        Assert.Contains("disk.failing", Keys(Look(Drive(false, "critical"))));
        Assert.Contains("disk.failing", Keys(Look(Drive(false, "unknown"))));
    }

    /// <summary>A box for hard disks names itself and not the disk inside, whatever is put into it.</summary>
    [Fact]
    public void Another_disk_in_the_same_box_does_not_get_the_errors_of_the_one_before()
    {
        Assert.Contains("disk.errors", Keys(Look(Drive(true))));
        var other = Drive(false, size: 500L << 30);
        Assert.DoesNotContain("disk.errors", Keys(Look(other)));
        Assert.Null(other.ToldAt);
        // A dying drive may forget even its size. It is the same one all the same.
        Look(Drive(true));
        Assert.Contains("disk.errors", Keys(Look(Drive(false, size: 0))));
    }

    /// <summary>The kept warning is about the drive that had number 1 before; what Windows has noted is about the one that has it now.</summary>
    [Fact]
    public void Errors_of_one_drive_are_not_told_as_those_of_another_that_has_its_number()
    {
        var items = HealthOrder.Finish([Of("disk.failing", "WDC WD20 (D:)", 1), Of("disk.logged", "Samsung SSD", 1, "4", "2026-12-30")], true);
        Assert.Equal(["disk.failing", "disk.logged"], Keys(items));
        Assert.Empty(items[0].Reasons);
        Assert.Single(HealthOrder.Finish([Of("disk.failing", "WDC WD20 (D: E:)", 1), Of("disk.logged", "WDC WD20 (#1)", 1, "4", "2026-12-30")], true));
    }

    [Fact]
    public void A_warning_is_not_taken_back_by_another_drive_with_its_number()
    {
        int look = 0;
        List<HealthCheck.Step> steps = [new("drives", "storage", l => { l.Add(Of("disk.failing", look == 0 ? "WDC WD20" : "Samsung SSD", 1)); if (look++ > 0) throw new IOException(); })];
        HealthCheck.AskAll(steps);
        Assert.Equal(["WDC WD20", "Samsung SSD"], HealthCheck.AskAll(steps).Where(i => i.Key == "disk.failing").Select(i => i.Args[0]));
    }

    private static void WithVolt(Func<MainViewModel, VoltDatabase, Task> test) => HomeStatusTests.InWindow(async () =>
    {
        using var dir = new TempDir();
        var db = VoltDatabase.Open(dir.Path); // closed by the services
        var capture = new PresentMonCapture { Find = () => null };
        var settings = new AppSettings { DataDirectory = dir.Path, AutoRecordIntroduced = true, AutoRecordGames = false, BackgroundRecording = false, CheckUpdates = false };
        using var services = new AppServices(settings, db, new SensorHub([]), new LhmSource(), capture, new FrameSource(capture));
        var main = new MainViewModel(services);
        await test(main, db);
        main.Shutdown();
    });

    /// <summary>The same as TakeOver stores after the PC went down: nobody knows the speed any more, the BIOS may have set it back.</summary>
    [Fact]
    public void A_memory_test_the_pc_did_not_survive_stands_in_the_list() => WithVolt(async (main, db) =>
    {
        var now = DateTime.UtcNow;
        const string kind = MemoryViewModel.MemoryRunKind;
        db.SaveRun(kind, now.AddHours(-3), "", """{"errors":14,"bytesTested":900,"memory":100,"speed":3600,"slots":["A2","B2"],"installed":200}""");
        db.SaveRun(kind, now.AddHours(-2), "", """{"errors":0,"bytesTested":500,"memory":100,"interrupted":true,"pass":3,"passes":10}""");
        db.SaveRun(kind, now.AddHours(-1), "", """{"errors":0,"bytesTested":900,"memory":100,"speed":2666,"slots":["A2","B2"],"installed":200}""");
        db.SaveRun(kind, now.AddHours(-4), "", """{"errors":0,"bytesTested":900,"memory":100}"""); // of an older version: says too little for this list
        main.Memory.OnShown();
        for (int i = 0; i < 500 && !main.Memory.HasTrials; i++) await Task.Delay(20);
        Assert.Equal(["ok", "warn", "bad"], main.Memory.Trials.Select(t => t.Kind));
        Assert.Equal(Loc.T("mem.badge.cut"), main.Memory.Trials[1].Result);
        Assert.All(main.Memory.Trials, t => Assert.Equal("", t.Slots)); // not known is no other slot
    });

    /// <summary>However the tick is set; the number followed the mouse only.</summary>
    [Fact]
    public void The_sum_of_the_cleanup_follows_the_ticks() => WithVolt((main, _) =>
    {
        int told = 0;
        main.Cleaner.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(CleanerViewModel.SelectedTotal)) told++; };
        var row = main.Cleaner.Rows[0];
        row.Selected = !row.Selected;
        Assert.Equal(1, told);
        row.Bytes = 5;
        Assert.Equal(1, told);
        return Task.CompletedTask;
    });

    /// <summary>Work that takes minutes ends while nobody touches the mouse; the buttons stayed grey until the next click.</summary>
    [Fact]
    public void Buttons_are_looked_at_again_when_the_work_ends() => WithVolt(async (main, _) =>
    {
        var page = main.Optimization;
        var states = new List<bool>();
        EventHandler note = (_, _) => states.Add(page.FlushDnsCommand.CanExecute(null));
        CommandManager.RequerySuggested += note;
        page.FlushDnsCommand.Execute(null);
        for (int i = 0; i < 1000 && page.Busy; i++) await Task.Delay(20);
        await Task.Delay(500);
        CommandManager.RequerySuggested -= note;
        GC.KeepAlive(note);
        Assert.False(page.Busy);
        Assert.NotEmpty(states);
        Assert.True(states[^1]);
    });
}
