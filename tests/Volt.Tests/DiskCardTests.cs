using Volt.Desktop.ViewModels;
using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>Words, symbol and colour of a drive come from one judgement and cannot contradict each other.</summary>
public class DiskCardTests
{
    private static DiskCard Card(Action<DiskDetail> change, bool elevated = true)
    {
        var d = new DiskDetail { Model = "X", Interface = "SATA", MediaType = "HDD", Health = "healthy" };
        change(d);
        return new DiskCard(d, elevated);
    }
    private static string Word(string key) => Volt.Desktop.Infrastructure.Loc.T("disk.health." + key);

    [Fact]
    public void A_drive_that_windows_calls_healthy_but_loses_data_is_not_called_healthy()
    {
        var bad = Card(d => d.PredictFailure = true);
        Assert.Equal(("bad", Word("critical"), "⛔"), (bad.HealthKind, bad.Health, bad.LifeText));
        var warn = Card(d => d.ReadErrorsUncorrected = 5);
        Assert.Equal(("warn", Word("warning"), "⚠"), (warn.HealthKind, warn.Health, warn.LifeText));
        var ok = Card(d => (d.ReliabilityAvailable, d.PowerOnHours) = (true, 100));
        Assert.Equal(("ok", Word("healthy"), "✓"), (ok.HealthKind, ok.Health, ok.LifeText));
    }

    [Fact]
    public void An_administrator_is_not_asked_for_administrator_rights()
    {
        Assert.Equal(Volt.Desktop.Infrastructure.Loc.T("disk.noDetails"), Card(_ => { }).NoDetails);
        Assert.Equal("", Card(_ => { }, elevated: false).NoDetails); // the page says it once, at the top
    }

    /// <summary>Without administrator rights only Windows has spoken; that must not look like an examined drive.</summary>
    [Fact]
    public void Only_a_drive_whose_counters_were_read_gets_the_green_tick()
    {
        var unread = new Volt.Desktop.ViewModels.DiskCard(new() { Model = "x", Health = "healthy" }, elevated: false);
        Assert.Equal((Word("windows"), "none", 0d), (unread.Health, unread.HealthKind, unread.LifeLeft));
        var read = new Volt.Desktop.ViewModels.DiskCard(new() { Model = "x", Health = "healthy", ReliabilityAvailable = true, PowerOnHours = 100 }, elevated: true);
        Assert.Equal((Word("healthy"), "ok", 100d), (read.Health, read.HealthKind, read.LifeLeft));
        // What speaks against a drive counts in any case.
        Assert.Equal("bad", new Volt.Desktop.ViewModels.DiskCard(new() { Model = "x", Health = "critical" }, elevated: false).HealthKind);
    }
}
