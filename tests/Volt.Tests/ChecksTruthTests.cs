using System.Diagnostics.Eventing.Reader;
using Volt.Core.Model;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.Services;
using Volt.Desktop.ViewModels;
using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>
/// "All checks" against the truth. ALL PCs HERE ARE MADE UP; what can be made for real is in tools/dev/checks-test.ps1. A healthy PC must get
/// no warning, and "no problems" must not be said of what nobody could look at.
/// </summary>
public class ChecksTruthTests
{
    private static List<HealthItem> Memory(bool laptop, int speed, params string[] parts)
    {
        var items = new List<HealthItem>();
        HealthCheck.Memory(new ConfigSnapshot { RamModules = [.. parts.Select((p, i) => new RamModule { Slot = "DIMM 0", Bank = $"CHANNEL {(char)('A' + i)}", PartNumber = p, CapacityBytes = 8L << 30, ConfiguredSpeed = speed })] }, items, laptop: laptop);
        return items;
    }

    // ---- false alarms on healthy PCs ----
    /// <summary>The modules are printed for more than the processor can do. "Enable XMP in the BIOS" was the advice, and no such laptop has it.</summary>
    [Theory]
    [InlineData(true, 2666, "CT8G4SFRA32A")]           // 10th generation Intel: 2666 is its limit
    [InlineData(true, 4800, "M425R1GB4BB0-CWM", "CT16G56C46S5")]
    [InlineData(true, 2933, "HMA81GS6DJR8N-XN")]
    [InlineData(true, 2400, "KF426S15IB/8")]           // with a profile, but a laptop cannot switch it on
    [InlineData(false, 2666, "CT16G4DFRA32A", "CT16G4DFRA32A")] // an office PC with an older processor
    [InlineData(false, 2666, "KVR32N22S8/8")]
    public void Memory_that_the_processor_holds_back_is_no_fault(bool laptop, int speed, params string[] parts)
    {
        var items = Memory(laptop, speed, parts);
        Assert.DoesNotContain(items, i => i.Level is HealthLevel.Warning or HealthLevel.Problem);
        Assert.DoesNotContain(items, i => new HealthRow(i).Advice.Contains("XMP", StringComparison.Ordinal));
    }

    /// <summary>And what can be switched on is still told.</summary>
    [Theory]
    [InlineData("F4-3600C16-8GVKC", 2133)]
    [InlineData("KF560C36BBE-16", 4800)]
    [InlineData("CMK16GX4M2B3200C16", 2400)]
    public void A_profile_that_is_off_is_still_a_warning(string part, int speed) => Assert.Contains(Memory(false, speed, part, part), i => i is { Key: "ram.slow", Level: HealthLevel.Warning });

    [Fact]
    public void A_mixed_set_with_one_gaming_kit_is_still_a_warning() => Assert.Contains(Memory(false, 2133, "F4-3600C16-8GVKC", "CT8G4DFRA32A"), i => i.Key == "ram.slow");

    [Fact]
    public void A_laptop_that_saves_its_battery_is_no_fault()
    {
        var panel = new DisplayInfo("Panel", "Card", true, new(1920, 1200, 60, 32), 120, new(1920, 1200, 120, 32), [60, 120]);
        var (battery, mains) = (new List<HealthItem>(), new List<HealthItem>());
        HealthCheck.DisplayRefresh([panel], battery, battery: true);
        HealthCheck.DisplayRefresh([panel], mains);
        Assert.Equal(("display.saving", HealthLevel.Info), (battery[0].Key, battery[0].Level));
        Assert.Equal(("display.lowRefresh", HealthLevel.Warning), (mains[0].Key, mains[0].Level));
        Assert.Contains("60", new HealthRow(battery[0]).Title);
    }

    /// <summary>The two devices every server of GitHub reports, word for word.</summary>
    [Fact]
    public void A_healthy_virtual_machine_gets_no_warning()
    {
        static DriverEntry Of(string name, int code, string id) => new(name, "", "", "", "", true, code) { InstanceId = id };
        var items = new List<HealthItem>();
        HealthCheck.Devices(items, [Of(@"VMBUS\{C376C1C3-D276-48D2-90A9-C04748072C60}", 28, @"VMBUS\{C376C1C3-D276-48D2-90A9-C04748072C60}\{C4E5E7D1-D748-4AFC-979D-683167910A55}"), Of("Microsoft Hyper-V Virtual Machine Bus Provider", 37, @"ROOT\VMBUS\0000")]);
        Assert.Equal("devices.ok", Assert.Single(items).Key);
        // A real fault in the same machine is still told.
        HealthCheck.Devices(items, [Of("Microsoft Hyper-V Network Adapter", 10, @"VMBUS\{F8615163-DF3E-46C5-913F-F2D2F965ED0E}\1")]);
        Assert.Equal("devices.problems", items[1].Key);

        items.Clear();
        HealthCheck.Memory(new ConfigSnapshot { Board = new() { Manufacturer = "Microsoft Corporation", Product = "Virtual Machine" }, RamModules = [new() { Slot = "M0001", CapacityBytes = 1L << 30 }, new() { Slot = "M0002", CapacityBytes = 15L << 30 }] }, items);
        Assert.Empty(items);
        Assert.False(HealthCheck.InVirtualMachine(new() { Manufacturer = "ASUSTeK COMPUTER INC.", Product = "TUF GAMING B550-PLUS" }));
    }

    /// <summary>Windows 11 on a server, started once in its life: "Slow Windows start".</summary>
    [Theory]
    [InlineData(1, HealthLevel.Info)]
    [InlineData(2, HealthLevel.Info)]
    [InlineData(3, HealthLevel.Warning)]
    public void The_first_start_of_a_fresh_Windows_is_no_habit(int starts, HealthLevel level)
    {
        var items = new List<HealthItem>();
        HealthCheck.Boot(items, ([.. Enumerable.Range(0, starts).Select(i => new BootRecord(DateTime.UtcNow.AddDays(-i), 130, 10, 120))], []));
        Assert.Equal(("boot.slow", level), (items[0].Key, items[0].Level));
    }

    // ---- not looked at is not healthy ----
    [Fact]
    public void A_log_that_cannot_be_read_is_told_once()
    {
        foreach (Exception why in new Exception[] { new EventLogException("The RPC server is unavailable"), new UnauthorizedAccessException() })
        {
            var items = new List<HealthItem>();
            Assert.False(HealthCheck.Logged(items, () => throw why));
            // As the other checks of the same log end: each for itself.
            items.Add(new("system", "boot.needsAdmin", HealthLevel.NotChecked));
            items.AddRange(new[] { "shortage", "disklog", "update", "wake" }.Select(n => new HealthItem("system", "failed", HealthLevel.NotChecked, HealthCheck.Named(n))));
            var all = HealthOrder.Finish(items, elevated: true);
            var one = Assert.Single(all);
            Assert.Equal(("log.unread", HealthLevel.NotChecked), (one.Key, one.Level));
            var row = new HealthRow(one);
            foreach (string n in HealthCheck.OfLog) Assert.Contains(Loc.T("health.check." + n), row.Title);
            Assert.True(row.Advice.Length > 0 && row.ActionTitle.Length > 0);
        }
        Assert.True(HealthCheck.Logged([], () => { }));
    }

    [Fact]
    public void The_headline_says_the_same_as_Home()
    {
        string found = Loc.T("home.fine"), partly = Loc.T("home.partly");
        Assert.StartsWith(found, HealthViewModel.SummaryOf(5, 0, 7, 0));
        Assert.StartsWith(partly, HealthViewModel.SummaryOf(5, 0, 7, 3));
        Assert.DoesNotContain(found, HealthViewModel.SummaryOf(5, 0, 7, 3));
        Assert.Equal(Loc.F("health.summary.issues", 2, 7), HealthViewModel.SummaryOf(5, 2, 7, 0));
        Assert.Equal(Loc.T("health.noData"), HealthViewModel.SummaryOf(0, 0, 0, 4));
    }

    [Fact]
    public void Several_failed_checks_are_one_line()
    {
        var all = HealthOrder.Finish([new("devices", "failed", HealthLevel.NotChecked, HealthCheck.Named("devices")), new("system", "log.unread", HealthLevel.NotChecked, HealthCheck.Named(HealthCheck.OfLog)),
            new("system", "failed", HealthLevel.NotChecked, HealthCheck.Named("update")), new("devices", "failed", HealthLevel.NotChecked, HealthCheck.Named("print"))], elevated: true);
        Assert.Equal(["devices", "print"], HealthOrder.UncheckedOf(Assert.Single(all, i => i.Key == "failed")));
        Assert.Equal(2, all.Count);
    }

    [Fact]
    public void After_the_log_was_cleared_lately_is_no_promise()
    {
        static HealthItem Of(DateTime? since) { var l = new List<HealthItem>(); HealthCheck.Stopped(l, 0, 0, 0, since); return Assert.Single(l); }
        Assert.Equal("crash.noneSince", Of(DateTime.UtcNow.AddDays(-2)).Key);
        Assert.Equal(HealthLevel.Ok, Of(DateTime.UtcNow.AddDays(-2)).Level); // a fresh Windows is no fault
        Assert.Equal("crash.none", Of(DateTime.UtcNow.AddDays(-200)).Key);
        Assert.Contains(DateTime.Now.AddDays(-2).Year.ToString(Loc.Instance.Localizer.Culture), new HealthRow(Of(DateTime.UtcNow.AddDays(-2))).Title);
    }

    /// <summary>"No blue screens in the last year" stood in the report while the page Crashes said that nobody knows.</summary>
    [Fact]
    public void The_report_does_not_know_more_than_the_page()
    {
        Assert.Equal(Loc.T("crash.a.unread"), PcReport.CrashLine(0, 0, null));
        Assert.Equal(Loc.T("crash.none"), PcReport.CrashLine(0, 0, DateTime.UtcNow.AddDays(-500)));
        Assert.NotEqual(Loc.T("crash.none"), PcReport.CrashLine(0, 0, DateTime.UtcNow.AddDays(-3)));
        Assert.Equal(Loc.F("report.pc.crashes", 1, 0), PcReport.CrashLine(1, 0, null)); // from a dump, without the log
    }
}
