using System.Diagnostics;
using Volt.Core.Sampling;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.Services;
using Volt.Desktop.ViewModels;
using Volt.Storage;
using Volt.Windows.Frames;
using Volt.Windows.Inventory;
using Volt.Windows.Sources;

namespace Volt.Tests;

/// <summary>A drive that dies answers late, with an error or not at all. None of that may look like "nothing found".</summary>
public class LateAnswerTests
{
    private static readonly TimeSpan Short = TimeSpan.FromSeconds(1);
    private static HealthItem W(string key, string name = "SSD") => new("storage", key, HealthLevel.Warning, name);
    private static string[] Keys(IEnumerable<HealthItem> items) => [.. items.Select(i => i.Key)];
    private static async Task Until(Func<bool> done) { for (int i = 0; i < 1500 && !done(); i++) await Task.Delay(20); Assert.True(done()); }

    // ---- a check that fails ----
    [Fact]
    public void A_check_that_fails_keeps_what_it_has_warned_of()
    {
        int look = 0;
        List<HealthCheck.Step> steps = [new("drives", "storage", l =>
        {
            look++;
            if (look == 1) { l.Add(W("disk.errors", "A")); l.Add(W("disk.failing", "B")); l.Add(new("storage", "disk.healthy", HealthLevel.Ok, "1")); return; }
            if (look == 2) { l.Add(W("disk.failing", "C")); throw new IOException("the drive does not answer"); }
            if (look == 3) throw new IOException();
            l.Add(W("disk.errors", "A"));
        })];
        Assert.Equal(["disk.errors", "disk.failing", "disk.healthy"], Keys(HealthCheck.AskAll(steps)));
        // Both old warnings, the new one that was found before the error, and that the check did not get to its end. "Healthy" is not repeated.
        Assert.Equal(["disk.errors", "disk.failing", "disk.failing", "failed"], Keys(HealthCheck.AskAll(steps)));
        Assert.Equal(4, HealthCheck.AskAll(steps).Count); // an error wipes nothing, however often it comes
        Assert.Equal(["disk.errors"], Keys(HealthCheck.AskAll(steps))); // a whole answer counts alone
    }

    [Fact]
    public void One_drive_is_not_told_twice_when_its_finding_has_changed()
    {
        int look = 0;
        HealthItem Of(string key) => W(key) with { Subject = "disk:0" };
        List<HealthCheck.Step> steps = [new("drives", "storage", l =>
        {
            if (++look == 1) { l.Add(Of("disk.errors")); return; }
            l.Add(new("storage", "link.slow", HealthLevel.Info, "SSD") { Subject = "disk:0" }); // about the same drive, but not about its health
            if (look == 3) l.Add(Of("disk.failing"));
            throw new IOException();
        })];
        HealthCheck.AskAll(steps);
        Assert.Equal(["disk.errors", "link.slow", "failed"], Keys(HealthCheck.AskAll(steps)));
        Assert.Equal(["link.slow", "disk.failing", "failed"], Keys(HealthCheck.AskAll(steps)));
    }

    // ---- a check that is late ----
    [Fact]
    public async Task A_late_answer_takes_the_place_of_late()
    {
        using var end = new ManualResetEventSlim();
        List<HealthCheck.Step> steps = [new("drives", "storage", l => { end.Wait(); l.Add(W("disk.failing")); }), new("print", "devices", l => l.Add(W("print.offline", "Office")))];
        var first = HealthCheck.AskRound(steps, patience: Short);
        var second = HealthCheck.AskRound(steps, patience: Short); // asked while it hangs: it waits for the same answer
        Assert.Equal(["late", "print.offline"], Keys(first.Items));
        Assert.Equal(["late", "print.offline"], Keys(second.Items));
        int told = 0;
        second.Changed += () => Interlocked.Increment(ref told);
        end.Set();
        await Until(() => Volatile.Read(ref told) == 1);
        Assert.Equal(["disk.failing", "print.offline"], Keys(second.Items));
        await Until(() => first.Items[0].Key == "disk.failing");
    }

    [Fact]
    public async Task A_late_error_keeps_the_warning()
    {
        using var end = new ManualResetEventSlim();
        int look = 0;
        List<HealthCheck.Step> steps = [new("drives", "storage", l => { if (++look == 1) { l.Add(W("disk.failing")); return; } end.Wait(); throw new IOException(); })];
        HealthCheck.AskAll(steps);
        var round = HealthCheck.AskRound(steps, patience: Short);
        Assert.Equal(["disk.failing", "late"], Keys(round.Items));
        end.Set();
        await Until(() => Keys(round.Items) is ["disk.failing", "failed"]);
    }

    /// <summary>The answer of the processor is asked apart from the others and put behind them.</summary>
    [Fact]
    public async Task Late_answers_of_a_second_part_come_too()
    {
        using var end = new ManualResetEventSlim();
        var all = HealthCheck.AskRound([new("print", "devices", l => l.Add(W("print.offline")))]).With(HealthCheck.AskRound([new("pace", "power", l => { end.Wait(); l.Add(W("cpu.slow")); })], patience: Short));
        Assert.Equal(["print.offline", "late"], Keys(all.Items));
        end.Set();
        await Until(() => Keys(all.Items) is ["print.offline", "cpu.slow"]);
    }

    [Fact]
    public void Home_learns_of_a_late_answer_without_asking_all_again() => HomeStatusTests.InWindow(async () =>
    {
        using var dir = new TempDir();
        var db = VoltDatabase.Open(dir.Path); // closed by the services
        var capture = new PresentMonCapture { Find = () => null };
        var settings = new AppSettings { DataDirectory = dir.Path, AutoRecordIntroduced = true, AutoRecordGames = false, BackgroundRecording = false, CheckUpdates = false };
        using var services = new AppServices(settings, db, new SensorHub([]), new LhmSource(), capture, new FrameSource(capture));
        var main = new MainViewModel(services);
        var home = main.Overview;
        using ManualResetEventSlim one = new(), two = new();
        int runs = 0;
        HealthRound Ask(ManualResetEventSlim end, string found) { runs++; return HealthCheck.AskRound([new("drives", "storage", l => { end.Wait(); l.Add(W("disk.failing", found)); })], patience: Short); }

        services.Findings.Checks = () => Ask(one, "Old");
        home.Show(await services.Findings.AskAsync(sensors: false));
        string drives = Loc.T("health.check.drives");
        Assert.Contains(drives, home.Unchecked);
        var at = services.Findings.Last!.AtUtc;
        one.Set();
        await Until(() => home.Attention.Any(a => a.Text.Contains("Old", StringComparison.Ordinal)));
        Assert.DoesNotContain(drives, home.Unchecked);
        Assert.Equal((at, 1), (services.Findings.Last!.AtUtc, runs));

        // An answer that belongs to a run nobody shows any more changes nothing.
        using var late = new ManualResetEventSlim();
        HealthRound? old = null;
        services.Findings.Checks = () => old = HealthCheck.AskRound([new("print", "devices", l => { late.Wait(); l.Add(W("print.offline", "Outdated")); })], patience: Short);
        await services.Findings.AskAsync(false, again: true);
        two.Set();
        services.Findings.Checks = () => Ask(two, "New");
        await services.Findings.AskAsync(false, again: true);
        late.Set();
        await Until(() => old!.Items.Any(i => i.Key == "print.offline"));
        await Task.Delay(300);
        Assert.Contains(home.Attention, a => a.Text.Contains("New", StringComparison.Ordinal));
        Assert.DoesNotContain(services.Findings.Last!.Items, i => i.Key is "print.offline" or "late");
        main.Shutdown();
    });

    // ---- the drives in three parts ----
    [Fact]
    public async Task What_needs_no_answer_of_the_drive_is_told_at_the_first_look()
    {
        using var end = new ManualResetEventSlim();
        var round = HealthCheck.AskRound(HealthCheck.DriveSteps(() => { end.Wait(); return [new() { Model = "SSD", Health = "critical", DiskNumber = 77 }]; }, TimeSpan.FromMilliseconds(200)), patience: TimeSpan.FromSeconds(8));
        Assert.Contains(round.Items, i => i.Key is "disk.space" or "disk.lowSpace");
        var late = Assert.Single(round.Items, i => i.Key == "late");
        Assert.Equal(["drives"], HealthOrder.UncheckedOf(late));
        end.Set();
        await Until(() => round.Items.Any(i => i.Key == "disk.failing"));
        Assert.DoesNotContain(round.Items, i => i.Key == "late");
    }

    [Fact]
    public void Drives_that_do_not_answer_are_known_by_what_windows_has_noted()
    {
        static DateTime Day(int d) => new(2026, 12, d, 0, 0, 0, DateTimeKind.Utc);
        List<DiskSeen> seen = [new(Day(1), 2, "WDC WD20EZBX-00AYRA0", 11), new(Day(20), 0, "WDC WD20EZBX-00AYRA0", 11), new(Day(20), 1, "Samsung SSD 970 EVO 500GB", 17), new(Day(10), 3, "SanDisk Ultra", 7)];
        var now = DiskErrors.Connected(seen, [@"SCSI\Disk&Ven_WDC&Prod_WD20EZBX-00AYRA0\4&1&0&000000", @"SCSI\Disk&Ven_NVMe&Prod_Samsung_SSD_970\5&2&0&000000"]);
        // The hard disk was number 2 once and is 0 now; the stick is not connected.
        Assert.Equal([new DiskNow(0, "WDC WD20EZBX-00AYRA0"), new DiskNow(1, "Samsung SSD 970 EVO 500GB")], now.OrderBy(d => d.Number));
        Assert.Empty(DiskErrors.Connected(seen, []));
        Assert.NotNull(DiskErrors.Present()); // the real PC, from the registry only
    }

    /// <summary>The errors in the log may come with the bare name, because the letters of the drive were not known then.</summary>
    [Fact]
    public void Findings_of_one_drive_are_merged_by_its_number()
    {
        HealthItem Logged(string name, string subject) => new("storage", "disk.logged", HealthLevel.Warning, name, "4", "2026-12-30") { Subject = subject };
        var failing = W("disk.failing", "WDC (D: E:)") with { Subject = "disk:1" };
        var one = Assert.Single(HealthOrder.Finish([failing, Logged("WDC (#1)", "disk:1")], true));
        Assert.Equal(("WDC (D: E:)", "logged"), (one.Args[0], Assert.Single(one.Reasons).Key));
        Assert.Equal(2, HealthOrder.Finish([failing, Logged("WDC (#2)", "disk:2")], true).Count);
    }

    // ---- an error that was swallowed ----
    private static SmartAttribute Pending(long raw) => new(197, DiskDetails.AttributeName(197), 100, 100, 0, raw);

    [Fact]
    public void A_drive_that_stops_telling_its_counters_does_not_become_healthy()
    {
        var told = new Dictionary<string, (DiskDetail, DateTime)>();
        DateTime start = new(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
        DiskDetail Now(bool smart, string health = "healthy") => new() { Model = "WD", Health = health, MediaType = "HDD", DiskNumber = 1, ReliabilityAvailable = true, PowerOnHours = 900, Smart = smart ? [Pending(3)] : [] };
        List<HealthItem> Look(DiskDetail d, int minute)
        {
            DiskDetails.Remember([d], _ => @"SCSI\1", start.AddMinutes(minute), told);
            var items = new List<HealthItem>();
            HealthCheck.Storage(items, [d]);
            return items;
        }
        Assert.Equal(["disk.errors"], Keys(Look(Now(smart: true), 0)));
        var second = Now(smart: false); // Windows still calls it healthy, and its own counters are gone
        var items = Look(second, 10);
        Assert.Equal(["disk.errors", "disk.silent"], Keys(items));
        Assert.Equal(start, second.ToldAt);
        Assert.Contains("WD", new HealthRow(items[1]).Title);
        Assert.Contains(Loc.T("health.check.drives"), HealthRow.Words(HealthOrder.UncheckedOf(items[1])));
        Assert.Contains("disk.failing", Keys(Look(Now(smart: false, health: "critical"), 20))); // what is new and worse counts
        Assert.Equal(["disk.errors"], Keys(Look(Now(smart: true), 30))); // it answers again
    }

    [Fact]
    public void A_healthy_drive_that_falls_silent_is_no_longer_called_healthy()
    {
        var told = new Dictionary<string, (DiskDetail, DateTime)>();
        DiskDetail Drive(bool counters) => new() { Model = "SSD", Health = "healthy", MediaType = "SSD", DiskNumber = 0, WearPercent = counters ? 5 : null, Nvme = counters ? new(0, 40, 100, 10, 5, 1, 1, 1, 900, 1, 0, 0, 0, 0) : null };
        DiskDetails.Remember([Drive(true)], _ => "x", DateTime.UtcNow, told);
        var d = Drive(false);
        DiskDetails.Remember([d], _ => "x", DateTime.UtcNow, told);
        var items = new List<HealthItem>();
        HealthCheck.Storage(items, [d]);
        Assert.Equal(["disk.silent"], Keys(items));
        Assert.Equal(HealthLevel.NotChecked, HealthCheck.OfDrive(d).Level);
        // Another drive in its place has promised nothing.
        var other = Drive(false);
        DiskDetails.Remember([other], _ => "y", DateTime.UtcNow, told);
        Assert.Null(other.ToldAt);
    }

    /// <summary>Numbers of yesterday must not be written down as those of today.</summary>
    [Fact]
    public void Old_counters_are_not_noted_again()
    {
        var known = new List<DriveRecord>();
        var d = new DiskDetail { Model = "WD", Health = "healthy", ReliabilityAvailable = true, PowerOnHours = 900, Smart = [Pending(3)], ToldAt = DateTime.UtcNow };
        Assert.False(DriveMemory.Note([d], known, DateTime.UtcNow));
        Assert.Empty(known);
    }

    [Fact]
    public void Drives_are_read_side_by_side_and_stay_in_order()
    {
        var clock = Stopwatch.StartNew();
        using var all = new Barrier(5); // each waits for the others: one after the other they would never end
        Assert.Equal([0, 10, 20, 30, 40], DiskDetails.SideBySide([0, 1, 2, 3, 4], i => { Assert.True(all.SignalAndWait(TimeSpan.FromSeconds(30))); Thread.Sleep((5 - i) * 20); return i * 10; }));
        Assert.InRange(clock.Elapsed.TotalSeconds, 0, 30);
        Assert.Throws<IOException>(() => DiskDetails.SideBySide<int, int>([1, 2], i => i == 2 ? throw new IOException() : i));
        Assert.Empty(DiskDetails.SideBySide<int, int>([], i => i));
    }
}
