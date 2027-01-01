using Volt.Desktop.Infrastructure;
using Volt.Windows.Inventory;
using static Volt.Windows.Inventory.ExtendedInventory;

namespace Volt.Tests;

/// <summary>Charging speed, sudden death at 72 % and 0.39 GHz (superuser.com/questions/1732383, 1769219, 1617971).</summary>
public class LaptopTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    public void The_flow_of_the_battery_is_in_watts()
    {
        Assert.Equal(new BatteryFlow(true, 20.5), FlowOf([(true, 20_500, 0)]));
        Assert.Equal(new BatteryFlow(false, -12), FlowOf([(false, 0, 12_000)]));
        Assert.Equal(new BatteryFlow(true, -8), FlowOf([(true, 0, 10_000), (true, 2_000, 0)])); // two batteries
        Assert.Null(FlowOf([(true, 0x80000000, 0)]));  // unknown
        Assert.Null(FlowOf([(true, -2147483648, 0)])); // the same, with a sign
        Assert.Null(FlowOf([]));
        Assert.True(new BatteryFlow(true, -8).WeakCharger);
        Assert.False(new BatteryFlow(true, -2).WeakCharger); // around the end of charging
        Assert.False(new BatteryFlow(false, -30).WeakCharger);
    }

    [Fact]
    public void Only_what_matters_is_told()
    {
        static List<HealthItem> Of(long full, BatteryFlow? flow, params BatteryInfo[] none) { var l = new List<HealthItem>(); HealthCheck.Battery(l, none.Length > 0 ? none : [new("B", 50_000, full, 300, 80)], flow); return l; }
        Assert.Empty(Of(45_000, new(true, 20)));
        Assert.Equal(["battery.weak"], Of(45_000, new(true, -9)).Select(i => i.Key));
        var worn = Assert.Single(Of(27_000, null));
        Assert.Equal(("battery.worn", "46"), (worn.Key, worn.Args[0]));
        Assert.Empty(Of(0, null)); // capacity unknown
        var desktop = new List<HealthItem>();
        HealthCheck.Battery(desktop, [], new(true, -50));
        Assert.Empty(desktop);
    }

    [Fact]
    public void A_processor_that_is_stuck_is_told_and_a_saving_one_is_not()
    {
        static List<HealthItem> Of(double measured, double rated) { var l = new List<HealthItem>(); HealthCheck.Pace(l, measured, rated); return l; }
        Assert.Equal(["0.39", "1.8"], Volt.Core.Localization.ArgText.Show(Assert.Single(Of(0.39, 1.8)).Args, System.Globalization.CultureInfo.GetCultureInfo("en-US")));
        Assert.Empty(Of(1.2, 1.8));
        Assert.Empty(Of(4.2, 3.6));
        Assert.Empty(Of(0.4, 0)); // Windows does not say what is ordinary
        foreach (string key in new[] { "cpu.slow", "battery.weak", "battery.worn" }) foreach (string part in new[] { ".title", ".detail", ".advice" }) Assert.NotEqual($"health.{key}{part}", Loc.F($"health.{key}{part}", "1", "2"));
    }

    [Fact]
    public void The_real_clock_is_measured()
    {
        double now = ProcessorPace.MeasureGHz(), rated = ProcessorPace.RatedGHz();
        output.WriteLine($"PACE measured {now:0.00} GHz, rated {rated:0.00} GHz");
        Assert.InRange(now, 0.5, 8);
        Assert.False(ProcessorPace.Stuck(now, rated));
    }
}
