using Microsoft.Win32;
using Volt.Core.Localization;
using Volt.Core.Sampling;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.Services;
using Volt.Desktop.ViewModels;
using Volt.Storage;
using Volt.Windows.Frames;
using Volt.Windows.Inventory;
using Volt.Windows.Optimization;
using Volt.Windows.Sources;

namespace Volt.Tests;

/// <summary>
/// Settings that are offered no longer: whoever has applied one with an older Volt keeps its undo. No real setting is touched here;
/// tweaks-test.ps1 -Older does the same with the real beta.39 on a server.
/// </summary>
public sealed class SlimSettingsTests : IDisposable
{
    private readonly string _root = $@"Software\VoltTests\{Guid.NewGuid():N}";
    public void Dispose() => Registry.CurrentUser.DeleteSubKeyTree(_root, throwOnMissingSubKey: false);

    private static readonly string[] Gone = ["uacprompt", "smartscreen", "powerplan", "transparency"];

    /// <summary>Notes word for word as beta.39 writes them.</summary>
    private static readonly Dictionary<string, string> Notes = new()
    {
        ["transparency"] = """[{"Hive":-2147483647,"Path":"Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize","Name":"EnableTransparency","Existed":true,"Kind":4,"Data":"1","NewKey":null}]""",
        ["smartscreen"] = """[{"Hive":-2147483646,"Path":"SOFTWARE\\Policies\\Microsoft\\Windows\\System","Name":"EnableSmartScreen","Existed":false,"Kind":4,"Data":null,"NewKey":null}]""",
        ["uacprompt"] = """[{"Hive":-2147483646,"Path":"SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Policies\\System","Name":"ConsentPromptBehaviorAdmin","Existed":true,"Kind":4,"Data":"5","NewKey":null},{"Hive":-2147483646,"Path":"SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Policies\\System","Name":"PromptOnSecureDesktop","Existed":true,"Kind":4,"Data":"1","NewKey":null}]""",
        ["powerplan"] = """["381b4222-f694-41f0-9685-ff5bb260df2e",""]""",
        ["telemetry"] = """[{"Hive":-2147483646,"Path":"SOFTWARE\\Policies\\Microsoft\\Windows\\DataCollection","Name":"AllowTelemetry","Existed":false,"Kind":4,"Data":null,"NewKey":null}]""",
        ["svc.diagtrack"] = """{"Start":2,"Delayed":0,"Running":true}""",
    };

    private static string Journal(params string[] ids) => System.Text.Json.JsonSerializer.Serialize(ids.Select(id => new OptimizationJournal.Entry(id, new DateTime(2026, 12, 30, 1, 2, 3, DateTimeKind.Utc), Notes[id])));

    private static void OnPage(string[] noted, Action<OptimizationViewModel, string> test)
    {
        using var dir = new TempDir();
        string file = Path.Combine(dir.Path, "optimization-journal.json");
        File.WriteAllText(file, Journal(noted));
        string before = File.ReadAllText(file);
        var capture = new PresentMonCapture { Find = () => null };
        using var services = new AppServices(new AppSettings { DataDirectory = dir.Path, AutoRecordIntroduced = true, AutoRecordGames = false, BackgroundRecording = false, CheckUpdates = false }, VoltDatabase.Open(dir.Path), new SensorHub([]), new LhmSource(), capture, new FrameSource(capture));
        HomeStatusTests.InWindow(() => { test(new MainViewModel(services).Optimization, file); return Task.CompletedTask; });
        if (noted.Length == 0) Assert.Equal(before, File.ReadAllText(file));
    }

    // ---- what an older Volt has applied ----
    [Fact]
    public void Nobody_is_offered_them_any_more() => OnPage([], (page, _) =>
    {
        foreach (string id in Gone.Append("telemetry").Append("svc.diagtrack")) Assert.DoesNotContain(page.Rows, r => r.Tweak.Id == id);
        Assert.Single(page.Rows, r => r.Tweak.Id == "diagnostics");
    });

    [Theory]
    [InlineData("uacprompt")]
    [InlineData("smartscreen")]
    [InlineData("powerplan")]
    [InlineData("transparency")]
    public void Whoever_has_applied_one_sees_it_until_it_is_undone(string id) => OnPage([id], (page, file) =>
    {
        string note = File.ReadAllText(file);
        var row = Assert.Single(page.Rows, r => Gone.Contains(r.Tweak.Id));
        Assert.Equal(id, row.Tweak.Id);
        Assert.True(row.Noted);
        foreach (var state in new[] { TweakState.Applied, TweakState.NotApplied })
        {
            row.Publish((state, null), keepSelection: false);
            Assert.False(row.Settled, "it would be hidden in the list, above all without administrator rights");
            Assert.NotEqual(Loc.T("opt.state.notApplied"), row.StateShort);
            Assert.False(row.CanSelect); // it is not offered once more
            Assert.Equal(!row.Tweak.NeedsAdmin || page.Elevated, row.CanUndo);
        }
        Assert.Contains(Loc.T("opt.badge.retired"), row.Badges);
        Assert.NotEqual($"opt.{id}.title", row.Title);
        page.LeaveOut();
        Assert.Contains(row, page.Rows);
        Assert.Equal(note, File.ReadAllText(file)); // opening Volt and the page changes nothing
        page.Journal.Remove(id);
        page.LeaveOut();
        Assert.DoesNotContain(row, page.Rows);
    });

    // ---- one switch for two settings ----
    private sealed class Service { public int Start = 2; public bool Running = true; }

    private (GroupTweak Group, Service Service, Func<int?> Value) Pair()
    {
        var service = new Service();
        var registry = new RegistryTweak { Id = "telemetry", Category = "privacy", Values = [new(RegistryHive.CurrentUser, _root + @"\DataCollection", "AllowTelemetry", 1)] };
        var diag = new ServiceTweak
        {
            Id = "svc.diagtrack", Category = "privacy", Service = "X", DesiredStart = 4, Source = () => (service.Start, 0, service.Running),
            Sc = (args, _) => { if (args.Contains("start= disabled")) service.Start = 4; else if (args.Contains("start= auto")) service.Start = 2; else if (args.StartsWith("stop")) service.Running = false; else if (args.StartsWith("start")) service.Running = true; },
        };
        return (new GroupTweak([registry, diag]) { Id = "diagnostics", Category = "privacy" }, service, () => { using var k = Registry.CurrentUser.OpenSubKey(_root + @"\DataCollection"); return k?.GetValue("AllowTelemetry") as int?; });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)] // only the amount of data was limited with beta.39
    [InlineData(false, true)] // only the service was switched off
    [InlineData(true, true)]
    public void The_switch_understands_what_was_applied_alone(bool data, bool service)
    {
        using var dir = new TempDir();
        var journal = new OptimizationJournal(Path.Combine(dir.Path, "j.json"));
        var (group, diag, value) = Pair();
        for (int i = 0; i < 2; i++) if (i == 0 ? data : service) { journal.Record(group.Parts[i].Id, group.Parts[i].Capture()); group.Parts[i].Apply(); } // as beta.39 did
        journal = new OptimizationJournal(Path.Combine(dir.Path, "j.json"));
        Assert.Equal(data && service ? TweakState.Applied : TweakState.NotApplied, group.Read());
        Assert.Equal(data || service, TweakNotes.Noted(group, journal));
        Assert.Equal(data == service ? null : data ? "half:telemetry" : "half:svc.diagtrack", group.CurrentText());

        TweakNotes.Apply(group, journal); // the rest
        Assert.Equal((TweakState.Applied, 1, 4, false), (group.Read(), value(), diag.Start, diag.Running));
        Assert.Equal(["svc.diagtrack", "telemetry"], journal.Entries.Select(e => e.Id).Order()); // a beta.39 understands these
        TweakNotes.Undo(group, new OptimizationJournal(Path.Combine(dir.Path, "j.json")));
        Assert.Equal((TweakState.NotApplied, null, 2, true), (group.Read(), value(), diag.Start, diag.Running));
        Assert.Empty(new OptimizationJournal(Path.Combine(dir.Path, "j.json")).Entries);
    }

    /// <summary>The service was off before Volt: that is not Volt's work, and undoing must not start it.</summary>
    [Fact]
    public void What_was_there_without_Volt_stays()
    {
        using var dir = new TempDir();
        var journal = new OptimizationJournal(Path.Combine(dir.Path, "j.json"));
        var (group, diag, value) = Pair();
        (diag.Start, diag.Running) = (4, false);
        Assert.False(TweakNotes.Noted(group, journal));
        TweakNotes.Apply(group, journal);
        Assert.Equal("telemetry", Assert.Single(journal.Entries).Id);
        TweakNotes.Undo(group, journal);
        Assert.Equal((null, 4, false), (value(), diag.Start, diag.Running));
    }

    [Fact]
    public void A_part_that_fails_keeps_its_note()
    {
        using var dir = new TempDir();
        var journal = new OptimizationJournal(Path.Combine(dir.Path, "j.json"));
        var (group, _, value) = Pair();
        TweakNotes.Apply(group, journal);
        var broken = new GroupTweak([group.Parts[0], new ServiceTweak { Id = "svc.diagtrack", Category = "privacy", Service = "X", DesiredStart = 4, Source = () => (4, 0, false), Sc = (_, _) => throw new InvalidOperationException("denied") }]) { Id = "diagnostics", Category = "privacy" };
        Assert.Throws<InvalidOperationException>(() => TweakNotes.Undo(broken, journal));
        Assert.Equal("svc.diagtrack", Assert.Single(journal.Entries).Id);
        Assert.Null(value()); // the other one is back
    }

    [Fact]
    public void A_half_applied_switch_is_seen_and_can_go_both_ways() => OnPage(["telemetry"], (page, _) =>
    {
        var row = page.Rows.Single(r => r.Tweak.Id == "diagnostics");
        row.Publish((TweakState.NotApplied, "half:telemetry"), keepSelection: false);
        Assert.True(row.Noted && !row.Settled);
        Assert.Contains(Loc.T("opt.half.telemetry"), row.Current);
        Assert.Equal((page.Elevated, page.Elevated), (row.CanUndo, row.CanSelect));
        foreach (string l in Localizer.Languages) foreach (string k in new[] { "opt.half.telemetry", "opt.half.svc.diagtrack", "opt.diagnostics.title", "opt.badge.retired" }) Assert.True(Localizer.Load(l).ContainsKey(k));
    });

    // ---- a laptop or not ----
    [Theory]
    [InlineData(false, true, 3)]      // desktop with an uninterruptible power supply
    [InlineData(false, true, 7)]
    [InlineData(true, true, 10)]
    [InlineData(true, false, 9)]      // laptop without its battery
    [InlineData(true, true, 31)]      // convertible
    [InlineData(true, true, 2)]       // "unknown": the battery decides
    [InlineData(false, false, 1)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void The_case_tells_more_than_the_battery(bool laptop, bool battery, params int[] cases) => Assert.Equal(laptop, ExtendedInventory.IsLaptop(cases, battery));

    // ---- drives ----
    private static readonly DateTime Day = new(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc);
    private static readonly Guid One = new("11111111-0000-0000-0000-000000000001"), Two = new("22222222-0000-0000-0000-000000000002");
    private const long Tb = 1_000_204_886_016;

    /// <summary>What was called "too equal" on a server was this: the log calls it "Virtual Disk", Windows "Msft Virtual Disk".</summary>
    [Fact]
    public void A_drive_whose_maker_is_told_apart_is_recognised()
    {
        List<DiskSeen> seen = [new(Day, 0, "Virtual Disk", 10, One, Tb), new(Day, 1, "Virtual Disk", 10, Two, Tb)];
        List<DiskNow> now = [new(0, "Msft Virtual Disk", Tb), new(1, "Msft Virtual Disk", Tb)];
        List<DiskError> errors = [new(Day.AddDays(1), 7, 1), new(Day.AddDays(2), 7, 1)];
        Assert.Equal(new DiskFault("Msft Virtual Disk", 2, Day.AddDays(2), 1, 2), Assert.Single(DiskErrors.OfConnected(errors, seen, now)));
        // Another drive with a name that only ends alike.
        Assert.Empty(DiskErrors.OfConnected(errors, [new(Day, 1, "SSD", 7, One, Tb / 2)], [new(1, "Samsung SSD", Tb)]));
    }

    [Fact]
    public void Of_equal_drives_all_are_named_and_none_is_blamed()
    {
        List<DiskDetail> disks = [new() { Model = "WDC", DiskNumber = 0, SizeBytes = Tb, Volumes = ["C:"] }, new() { Model = "WDC", DiskNumber = 1, SizeBytes = Tb }, new() { Model = "Other", DiskNumber = 2, SizeBytes = Tb, Volumes = ["X:"] }];
        var fault = Assert.Single(DiskErrors.OfConnected([new(Day.AddDays(1), 7, 1), new(Day.AddDays(2), 154, 1)], [new(Day, 0, "WDC", 11, default, Tb), new(Day, 1, "WDC", 11, default, Tb)], DiskErrors.Now(disks)));
        var items = new List<HealthItem>();
        HealthCheck.Logged(items, [fault], disks);
        HealthCheck.Retried(items, [fault], disks);
        foreach (var i in items)
        {
            var row = new HealthRow(i);
            Assert.EndsWith(".alike", i.Key);
            Assert.Equal((HealthLevel.Warning, ""), (i.Level, i.Subject)); // no single drive gets a mark on its card
            foreach (string part in new[] { "WDC", "C:", "#1", "TB" }) Assert.Contains(part == "TB" && Loc.Instance.Language == "ru" ? "ТБ" : part, row.Title);
            Assert.DoesNotContain("X:", row.Title);
            Assert.True(row.Advice.Length > 0);
        }
        items.Clear();
        HealthCheck.Logged(items, [fault]); // the drives do not answer
        Assert.DoesNotContain("{", new HealthRow(items[0]).Title);
        Assert.False(new HealthRow(items[0]).Title.TrimEnd().EndsWith(':'));
    }

    /// <summary>A server had drives of 300 MB and its own of 256 GB under one name.</summary>
    [Fact]
    public void A_drive_of_another_size_is_not_suspected()
    {
        List<DiskDetail> disks = [new() { Model = "X", DiskNumber = 0, SizeBytes = 4 * Tb, Volumes = ["C:"] }, new() { Model = "X", DiskNumber = 1, SizeBytes = Tb, Volumes = ["D:"] }, new() { Model = "X", DiskNumber = 2, SizeBytes = Tb, Volumes = ["E:"] }];
        List<DiskSeen> seen = [.. disks.Select(d => new DiskSeen(Day, d.DiskNumber, "X", 11, default, d.SizeBytes))];
        string Title(int number) { var l = new List<HealthItem>(); HealthCheck.Logged(l, DiskErrors.OfConnected([new(Day.AddDays(1), 7, number), new(Day.AddDays(2), 7, number)], seen, DiskErrors.Now(disks)), disks); return new HealthRow(Assert.Single(l)).Title; }
        Assert.DoesNotContain("C:", Title(1));
        Assert.Contains("D:", Title(1));
        Assert.Contains("E:", Title(1));
        Assert.DoesNotContain("D:", Title(0)); // the only one of its size is certain, although the log knows no identity
    }

    [Fact]
    public void Errors_of_nobody_known_are_told_without_a_warning()
    {
        List<DiskError> errors = [new(Day, 7, 3), new(Day, 154, 3), new(Day, 153, 3)];
        Assert.Equal(2, DiskErrors.Unassigned(errors, []));                                            // without administrator rights
        Assert.Equal(0, DiskErrors.Unassigned(errors, [new(Day.AddDays(-1), 3, "Stick", 7, One, 1)])); // known, and not connected any more
        var i = new HealthItem("storage", "disk.logged.unknown", HealthLevel.NotChecked, "2");
        Assert.Equal(["disklog"], HealthOrder.UncheckedOf(i));
        Assert.Contains("2", new HealthRow(i).Title);
    }
}

/// <summary>Two real equal drives made by Windows. Only the kind of connection is made up: for mounted image files Volt is silent on purpose.</summary>
[Collection("virtual drives"), Trait(VirtualDrive.Trait, VirtualDrive.Drives)]
public class EqualDrivesTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    public void Two_equal_virtual_drives()
    {
        if (!VirtualDrive.Here) return;
        using var a = new VirtualDrive("RQ", "vhdx", output.WriteLine);
        a.Create(300, "expandable", "NTFS");
        using var b = new VirtualDrive("PO", "vhdx", output.WriteLine);
        b.Create(300, "expandable", "NTFS");
        var disks = DiskDetails.Read();
        var (one, two) = (disks.Single(d => d.Volumes.Contains(a.Letter)), disks.Single(d => d.Volumes.Contains(b.Letter)));
        Assert.Equal((one.Model, one.SizeBytes), (two.Model, two.SizeBytes));
        List<DiskSeen> seen = [];
        VirtualDrive.Until(() => (seen = DiskErrors.Seen()).Count(s => s.Number == one.DiskNumber || s.Number == two.DiskNumber) >= 2, "Windows has not noted the drives");
        foreach (var s in seen.TakeLast(4)) output.WriteLine($"{s} {one.Model}");
        seen = [.. seen.Select(s => s with { Bus = 11 })];
        var soon = DateTime.UtcNow.AddMinutes(1);
        List<DiskError> errors = [new(soon, 7, two.DiskNumber), new(soon, 154, two.DiskNumber)];
        string Said(List<DiskSeen> known)
        {
            var items = new List<HealthItem>();
            HealthCheck.Logged(items, DiskErrors.OfConnected(errors, known, DiskErrors.Now(disks)), disks);
            return $"{Assert.Single(items).Key}: {new HealthRow(items[0]).Title}";
        }
        string certain = Said(seen), unsure = Said([.. seen.Select(s => s with { Id = default })]);
        output.WriteLine(certain);
        output.WriteLine(unsure);
        Assert.StartsWith("disk.logged:", certain);
        Assert.Contains(b.Letter, certain);
        Assert.DoesNotContain(a.Letter, certain);
        Assert.StartsWith("disk.logged.alike:", unsure);
        Assert.Contains(a.Letter, unsure);
        Assert.Contains(b.Letter, unsure);
        Assert.DoesNotContain("C:", unsure); // the drive of the server has the same name and another size
    }
}
