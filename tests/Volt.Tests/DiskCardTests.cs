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
        var ok = Card(_ => { });
        Assert.Equal(("ok", Word("healthy"), "✓"), (ok.HealthKind, ok.Health, ok.LifeText));
    }

    [Fact]
    public void An_administrator_is_not_asked_for_administrator_rights()
    {
        Assert.Equal(Volt.Desktop.Infrastructure.Loc.T("disk.noDetails"), Card(_ => { }).NoDetails);
        Assert.Equal("", Card(_ => { }, elevated: false).NoDetails); // the page says it once, at the top
    }
}
