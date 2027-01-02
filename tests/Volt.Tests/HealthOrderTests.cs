using System.Diagnostics;
using Volt.Core.Localization;
using Volt.Core.Model;
using Volt.Core.Sampling;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.Services;
using Volt.Desktop.ViewModels;
using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>Each check was written on its own. This is about their sum: one list with what matters first and nothing twice.</summary>
public class HealthOrderTests
{
    private static HealthItem W(string key, params string[] args) => new("x", key, HealthLevel.Warning, args);
    private static string[] Keys(IEnumerable<HealthItem> items) => [.. items.Select(i => i.Key)];
    /// <summary>All findings there are, by their titles.</summary>
    private static IEnumerable<string> All() => Localizer.Load("en").Keys.Where(k => k.StartsWith("health.", StringComparison.Ordinal) && k.EndsWith(".title", StringComparison.Ordinal)).Select(k => k[7..^6]);

    [Fact]
    public void Of_ten_findings_the_one_that_costs_data_stands_first()
    {
        // In the order in which they were written down, and shown on Home until now.
        var items = HealthOrder.Finish([W("ram.slow", "2133", "3600"), W("display.lowRefresh"), W("usb.slow", "stick"), W("disk.grown", "HDD"), W("print.offline", "Office"), W("crash.blue", "1"), W("battery.worn"), W("boot.slow"), W("temp.cpuHigh", "96"), W("disk.failing", "SSD")], true);
        Assert.Equal(["disk.grown", "disk.failing", "crash.blue", "temp.cpuHigh", "print.offline", "boot.slow", "ram.slow", "display.lowRefresh", "battery.worn", "usb.slow"], Keys(items));
        // The level comes before the weight, except for a drive that is losing data at this moment.
        Assert.Equal("cpu.slow", HealthOrder.Finish([W("disk.failing", "a"), W("cpu.slow") with { Level = HealthLevel.Problem }], true)[0].Key);
    }

    [Fact]
    public void Every_finding_has_its_place()
    {
        Assert.DoesNotContain(All(), k => HealthOrder.WeightOf(k) == int.MaxValue);
        Assert.True(All().Count() > 80);
    }

    [Fact]
    public void One_drive_is_one_finding_with_all_its_reasons()
    {
        var items = HealthOrder.Finish([W("disk.errors", "WD") with { Reasons = [new("readErrors", 3L)] }, W("disk.logged", "WD", "4", "2026-12-30"), W("disk.retried", "WD", "9", "30.12.2026"), W("disk.logged", "Other", "2", "2026-12-01")], true);
        Assert.Equal(["disk.logged", "disk.errors"], Keys(items)); // the one of the other drive stays on its own
        Assert.Equal(["readErrors", "logged", "retried"], items[1].Reasons.Select(r => r.Key));
        string detail = new HealthRow(items[1]).Detail;
        Assert.Contains("2026-12-30", detail);
        Assert.Contains("9", detail);
        // New cable errors and drives that have to be asked again are one cable; an error of the hardware is not.
        Assert.Equal(["disk.cable"], Keys(HealthOrder.Finish([W("disk.cable", "WD"), W("disk.retried", "WD", "9", "x")], true)));
        Assert.Equal(2, HealthOrder.Finish([W("disk.cable", "WD"), W("disk.logged", "WD", "9", "x")], true).Count);
    }

    [Fact]
    public void What_has_one_way_out_is_told_once()
    {
        Assert.Equal(["update.space"], Keys(HealthOrder.Finish([W("disk.lowSpace", "C:"), W("update.space", "u")], true)));
        Assert.Equal(["memory.shortSmall"], Keys(HealthOrder.Finish([W("pagefile.off"), W("memory.shortSmall", "3")], true)));
        Assert.Equal(["reboot.pending"], Keys(HealthOrder.Finish([W("uptime.long", "40"), W("reboot.pending", "update")], true)));
    }

    /// <summary>Four lines said one after the other that Volt has no administrator rights.</summary>
    [Fact]
    public void Missing_rights_are_one_line_that_names_what_is_missing()
    {
        HealthItem[] found = [.. new[] { "temp.unavailable", "disk.noCounters", "boot.needsAdmin", "awake.needsAdmin" }.Select(k => new HealthItem("x", k, HealthLevel.NotChecked, "SSD"))];
        var one = Assert.Single(HealthOrder.Finish(found, elevated: false));
        Assert.Equal(["cpuheat", "drives", "boot", "awake"], HealthOrder.UncheckedOf(one));
        var row = new HealthRow(one);
        Assert.Contains(Loc.T("health.check.drives"), row.Title);
        Assert.DoesNotContain("check:", row.Title);
        Assert.Equal("access", row.Destination);
        // With the rights each has a reason of its own, for example a USB drive without counters.
        Assert.Equal(4, HealthOrder.Finish(found, elevated: true).Count);
    }

    [Fact]
    public void Findings_that_belong_together_know_each_other()
    {
        var items = HealthOrder.Finish([W("cpu.slow", "1.2", "3.8"), W("temp.cpuLimit", "94", "95"), W("usb.slow", "stick"), new("x", "pcie.ok", HealthLevel.Ok, "card")], true);
        HealthItem Of(string key) => items.Single(i => i.Key == key);
        Assert.Equal(["temp.cpuLimit"], Keys(Of("cpu.slow").Related));
        Assert.Equal(["cpu.slow"], Keys(Of("temp.cpuLimit").Related));
        Assert.Empty(Of("usb.slow").Related);
        Assert.Contains("94", new HealthRow(Of("cpu.slow")).Related);
        Assert.Equal("", new HealthRow(Of("usb.slow")).Related);
    }

    // ---- the buttons ----
    [Fact]
    public void Every_button_has_words_and_stands_next_to_an_advice()
    {
        int seen = 0;
        foreach (string key in All().Where(k => k is not ("crash.none" or "crash.noneSince")))
        {
            var row = new HealthRow(new("x", key, HealthLevel.Warning, "1", "2", "3", "4", "5"));
            if (row.Destination is null) { Assert.Equal("", row.ActionTitle); continue; }
            seen++;
            Assert.True(row.HasAdvice, $"{key}: the button is part of the advice and would not be seen");
            foreach (string l in Localizer.Languages) Assert.True(Localizer.Load(l).ContainsKey(HealthAction.Of(row.Item)!.TitleKey), key);
        }
        Assert.True(seen >= 40, $"{seen}");
        Assert.Null(HealthAction.Of(new("x", "disk.failing", HealthLevel.Ok, "a"))); // nothing to repair
    }

    [Theory]
    [InlineData("memory.shortSmall", "pagefile")] // led to the list of parts
    [InlineData("pagefile.off", "pagefile")]
    [InlineData("boot.slow", "startup")] // had none
    [InlineData("display.lowRefresh", "ms-settings:display-advanced")] // led to the list of parts
    [InlineData("gpudriver.none", "nav.drivers")] // led to the list of parts
    [InlineData("usb.flapping", null)] // led to the drivers, and a cable is not repaired there
    [InlineData("usb.slow", null)]
    [InlineData("ram.single", null)] // led to the memory test
    [InlineData("readonly.disk", null)]
    [InlineData("print.stopped", "services.msc")]
    [InlineData("update.service", "services.msc")]
    [InlineData("update.store", "ms-settings:windowsupdate")]
    public void A_button_leads_to_the_repair(string key, string? target) => Assert.Equal(target, HealthAction.Of(W(key, "a"))?.Target);

    [Theory]
    [InlineData("disk.grown", "nav.disks")]
    [InlineData("crash.blue", "nav.crashes")]
    [InlineData("display.lowRefresh", "nav.health")] // not straight into the settings of Windows: why, is said in the list
    [InlineData("disk.retried", "nav.health")] // the page of the drives does not know these errors
    public void Home_leads_to_the_explanation(string key, string target) => Assert.Equal(target, HealthAction.HomeTarget(W(key, "a")));

    // ---- time ----
    [Fact]
    public void A_check_that_hangs_holds_up_nobody()
    {
        using var end = new ManualResetEventSlim();
        int asked = 0;
        List<HealthCheck.Step> steps = [new("drives", "storage", _ => { Interlocked.Increment(ref asked); end.Wait(); }), new("crash", "crashes", l => l.Add(W("crash.blue", "1"))), new("print", "devices", _ => throw new InvalidOperationException())];
        var clock = Stopwatch.StartNew();
        var items = HealthCheck.AskAll(steps, patience: TimeSpan.FromSeconds(1.5));
        Assert.InRange(clock.Elapsed.TotalSeconds, 1, 20);
        Assert.Equal(["late", "crash.blue", "failed"], Keys(items));
        Assert.Contains(Loc.T("health.check.drives"), new HealthRow(items[0]).Title);
        Assert.Contains(Loc.T("health.check.print"), new HealthRow(items[2]).Title); // it only said "this check", and nobody knew which
        // Asked again while it still hangs: the answer is there at once, and no second thread hangs next to the first.
        clock.Restart();
        Assert.Equal("late", HealthCheck.AskAll(steps, patience: TimeSpan.FromSeconds(60))[0].Key);
        Assert.InRange(clock.Elapsed.TotalSeconds, 0, 20);
        Assert.Equal(1, asked);
        end.Set();
        for (int i = 0; i < 100 && asked == 1; i++) { Thread.Sleep(50); HealthCheck.AskAll(steps, patience: TimeSpan.FromSeconds(60)); }
        Assert.Equal(2, asked); // it answers again and is asked again
    }

    /// <summary>A drive that dies stops answering. At that moment its finding disappeared from Home, and "nothing wrong in what was checked" stood there.</summary>
    [Fact]
    public void A_check_that_hangs_keeps_what_it_has_found_before()
    {
        using var end = new ManualResetEventSlim();
        bool hang = false;
        List<HealthCheck.Step> steps = [new("drives", "storage", l => { if (Volatile.Read(ref hang)) end.Wait(); l.Add(W("disk.failing", "SSD")); l.Add(new("x", "disk.space", HealthLevel.Ok, "C:")); })];
        Assert.Equal(["disk.failing", "disk.space"], Keys(HealthCheck.AskAll(steps)));
        Volatile.Write(ref hang, true);
        Assert.Equal(["disk.failing", "late"], Keys(HealthCheck.AskAll(steps, patience: TimeSpan.FromSeconds(1))));
        Assert.Equal(["disk.failing", "late"], Keys(HealthCheck.AskAll(steps, patience: TimeSpan.FromSeconds(1)))); // and while it still hangs
        end.Set();
    }

    [Fact]
    public void Every_check_has_a_name_in_both_languages()
    {
        HealthCheck.Run(new ConfigSnapshot(), [], []);
        var names = HealthCheck.LastTimes.Select(t => t.Name).Concat(["heat", "cpuheat", "channels"]).Distinct().ToList();
        Assert.True(names.Count > 15);
        foreach (string l in Localizer.Languages) Assert.DoesNotContain(names, n => !Localizer.Load(l).ContainsKey("health.check." + n));
    }

    // ---- temperatures ----
    private static List<HealthItem> Heat(double? celsius, bool sensors = true, bool driver = true, bool arm = false)
    {
        var metric = new MetricInfo("cpu/t", "cpu", "CPU", MetricKind.Temperature, "°C", "test", MetricRole.CpuTemperature);
        LiveValue value = new(celsius ?? double.NaN, celsius is null ? SampleStatus.NotSupported : SampleStatus.Ok, true, 0, 0, 0, 1, DateTime.UtcNow);
        return HealthFindings.Heat([metric], [value], _ => ([], []), [], 95, sensors, driver, arm);
    }

    [Fact]
    public void A_temperature_nobody_read_is_not_cool()
    {
        Assert.Empty(Heat(50));
        Assert.Equal("temp.unavailable", Assert.Single(Heat(null, driver: false)).Key);
        Assert.Equal("temp.arm", Assert.Single(Heat(null, arm: true, driver: false)).Key);
        // The driver is there and the sensor stays silent, or the sensors are still starting: that was not mentioned at all.
        Assert.Equal(["cpuheat"], HealthOrder.UncheckedOf(Assert.Single(Heat(null))));
        Assert.Equal(["heat"], HealthOrder.UncheckedOf(Assert.Single(Heat(null, sensors: false, driver: false)))); // then really none was read
    }

    [Fact]
    public void One_bad_moment_is_no_fault_yet()
    {
        static HealthItem[] Of(int stops, int blue, int gpu) { var l = new List<HealthItem>(); HealthCheck.Stopped(l, stops, blue, gpu); return [.. l]; }
        Assert.Equal([HealthLevel.Warning, HealthLevel.Warning, HealthLevel.Info], Of(1, 1, 1).Select(i => i.Level));
        Assert.Equal([HealthLevel.Problem, HealthLevel.Problem, HealthLevel.Warning], Of(2, 2, 2).Select(i => i.Level));
    }
}
