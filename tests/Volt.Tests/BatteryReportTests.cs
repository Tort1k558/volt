using Volt.Desktop.Infrastructure;
using Volt.Desktop.ViewModels;
using Volt.Windows.Inventory;
using static Volt.Windows.Inventory.ExtendedInventory;

namespace Volt.Tests;

/// <summary>What Windows notes about the battery: loss in sleep, hours in use, a charge that stops on purpose.</summary>
public class BatteryReportTests
{
    /// <summary>
    /// Numbers of two real laptops, a Dell Inspiron 5579 and a RedmiBook 15: when, duration in 100 ns, plugged in, what, energy, full charge.
    /// From reports in shamith2/batteryRL (MIT, (c) 2024 Shamith Achanta) and Kal215/cekbekas (MIT, (c) 2026 Kal215).
    /// </summary>
    private const string Dell = """
        2022-02-10T11:31:56Z 0 0 Active 0 8026
        2022-02-10T11:31:56Z 133289177432 0 Suspend 843 8026
        2022-02-10T15:14:05Z 357333636686 1 Active -2827 8026
        2022-02-12T18:10:09Z 200267396 0 Active 91 8026
        2022-02-12T18:10:29Z 788377641098 0 Suspend -354 8026
        2022-02-13T16:04:26Z 122692759701 1 Active 92 8026
        2022-02-14T06:07:06Z 226475005 0 Active 126 8026
        2022-02-14T06:07:28Z 347345801207 0 Suspend 102 8026
        2022-02-14T15:46:23Z 73253971151 1 Active -1676 8026
        2022-02-14T17:48:28Z 106983191906 1 Suspend 0 8026
        2022-02-15T04:12:11Z 5581295295 0 Active 1528 8026
        2022-02-15T04:21:29Z 414423313459 0 Suspend 103 8026
        2022-02-15T15:52:11Z 57732394857 1 Active -2121 8026
        """;
    private const string Redmi = """
        2026-12-10T02:23:57Z 378565639 0 ConnectedStandby 152 45463
        2026-12-10T02:24:35Z 32673337167 0 Suspend 2644 45463
        2026-12-10T03:19:02Z 350230621 0 ConnectedStandby 213 45463
        2026-12-10T03:20:47Z 1562949231 0 Active 852 45463
        2026-12-10T08:32:16Z 44197398360 0 Suspend -28971 44050
        """;

    private static string Xml(string usage, string history = "") => $"<?xml version=\"1.0\"?><BatteryReport xmlns=\"http://schemas.microsoft.com/battery/2012\"><RecentUsage>"
        + string.Concat(usage.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(l => l.Split(' ')).Select(p => $"<UsageEntry Timestamp=\"{p[0]}\" Duration=\"{p[1]}\" Ac=\"{p[2]}\" EntryType=\"{p[3]}\" Discharge=\"{p[4]}\" FullChargeCapacity=\"{p[5]}\" />"))
        + "</RecentUsage><History>"
        + string.Concat(history.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(l => l.Split(' ')).Select(p => $"<HistoryEntry FullChargeCapacity=\"{p[0]}\" ActiveDcTime=\"{p[1]}\" ActiveDcEnergy=\"{p[2]}\" />"))
        + "</History></BatteryReport>";

    [Fact]
    public void Real_nights_are_read()
    {
        var r = BatteryReport.Parse(Xml(Dell))!;
        // 3.7, 9.6 and 11.5 hours; the one of 22 hours was charged meanwhile and the one on the mains does not count.
        Assert.Equal([3.7, 9.6, 11.5], r.Sleeps.Select(s => Math.Round(s.Hours, 1)));
        Assert.Equal([10.5, 1.3, 1.3], r.Sleeps.Select(s => Math.Round(s.LostPercent, 1)));
        Assert.Equal(0.13, r.UsualLossPerHour!.Value, 2);
        Assert.False(r.DrainsInSleep); // one bad night is no habit
        Assert.Empty(BatteryReport.Parse(Xml(Redmi))!.Sleeps); // an hour says little, and the other one was charged
    }

    [Fact]
    public void A_laptop_that_does_not_really_sleep_is_told()
    {
        // Three nights of eight hours in pieces, 24, 20 and 28 % each. Made up.
        string night = string.Join('\n', new[] { 12_000, 10_000, 14_000 }.SelectMany((lost, i) => new[]
        {
            $"2026-12-0{i + 1}T22:00:00Z 72000000000 0 ConnectedStandby {lost / 2} 50000", $"2026-12-0{i + 1}T23:59:59Z 216000000000 0 Suspend {lost / 2} 50000", $"2026-12-0{i + 2}T06:00:00Z 36000000000 1 Active 0 50000",
        }));
        var r = BatteryReport.Parse(Xml(night))!;
        Assert.Equal([24, 20, 28], r.Sleeps.Select(s => Math.Round(s.LostPercent)));
        Assert.True(r.DrainsInSleep);
        var items = new List<HealthItem>();
        HealthCheck.Battery(items, [new("B", 57_000, 50_000, 100, 70)], null, r);
        var i = Assert.Single(items);
        Assert.Equal(("battery.sleep", "24", "3.0"), (i.Key, i.Args[0], Volt.Core.Localization.ArgText.Show(i.Args[1], System.Globalization.CultureInfo.GetCultureInfo("en-US"))));
        Assert.Equal("ms-settings:powersleep", HealthAction.Of(i)!.Target);
        Assert.Equal("battery", PartNotes.PartOf(i));
    }

    [Fact]
    public void Nonsense_of_Windows_is_not_passed_on()
    {
        // Seen in real reports: a duration of a million years, and energy that would last 37,000 hours.
        Assert.Empty(BatteryReport.Parse(Xml("2026-12-01T22:00:00Z 18446744073709395704 0 Suspend 100 50000\n2026-12-02T22:00:00Z 360000000000 0 Suspend 100 50000"))!.Sleeps);
        Assert.Null(BatteryReport.Parse(Xml("", "44050 PT200H 180000\n44050 PT20H 9000"))!.HoursInUse);
        Assert.Null(BatteryReport.Parse(Xml("", "57532 PT20M 9000"))!.HoursInUse); // hardly used
        Assert.Null(BatteryReport.Parse("no report"));
        Assert.Empty(BatteryReport.Parse("<BatteryReport xmlns=\"http://schemas.microsoft.com/battery/2012\"/>")!.Sleeps);
        Assert.Null(BatteryReport.Parse(Xml(""))!.UsualLossPerHour);
    }

    [Fact]
    public void Hours_in_use_come_from_what_was_really_used()
    {
        // 30 Wh in 3 hours and 20 Wh in 2: 10 W, and 40 Wh last four hours. A day with a negative number is left out.
        var r = BatteryReport.Parse(Xml("", "42000 PT3H 30000\n41000 PT2H 20000\n40000 PT37S -46"))!;
        Assert.Equal(4, r.HoursInUse!.Value, 6);
        var rows = BatterySection.Of([new("B", 80_000, 40_000, null, 50)], new(false, -10) { RemainingMWh = 25_000 }, r).Rows;
        Assert.Equal(Loc.F("system.battery.lastsNew", BatterySection.Time(4), BatterySection.Time(8)), rows.Single(x => x.Name == Loc.T("system.battery.lasts")).Value);
        Assert.Contains(BatterySection.Time(2.5), rows.Single(x => x.Name == Loc.T("system.battery.now")).Value);
        Assert.Equal(Loc.F("system.battery.time", 2, "05"), BatterySection.Time(2.0833));
    }

    [Fact]
    public void A_charge_that_stops_on_purpose_is_no_fault()
    {
        static BatteryInfo B(int? charge) => new("B", 50_000, 48_000, null, charge);
        Assert.Equal(80, HeldAt([B(80)], new(true, 0)));
        Assert.Null(HeldAt([B(80)], new(true, 20)));  // charging
        Assert.Null(HeldAt([B(80)], new(false, 0)));  // not plugged in
        Assert.Null(HeldAt([B(97)], new(true, 0)));   // full enough
        Assert.Null(HeldAt([B(12)], new(true, 0)));   // that is a fault, and not on purpose
        Assert.Null(HeldAt([B(80), B(20)], new(true, 0)));
        Assert.Null(HeldAt([B(null)], new(true, 0)));
        Assert.Null(HeldAt([B(80)], null));
        var items = new List<HealthItem>();
        HealthCheck.Battery(items, [B(80)], new(true, 0));
        Assert.Equal(HealthLevel.Info, Assert.Single(items).Level);
        Assert.Null(new BatteryFlow(true, 20) { RemainingMWh = 10 }.HoursLeft);
        Assert.Null(new BatteryFlow(false, -10).HoursLeft);
    }

    [Fact]
    public void Everything_has_words()
    {
        foreach (string key in new[] { "battery.sleep", "battery.held" })
        {
            foreach (string part in new[] { "title", "detail" }) Assert.True(Loc.Instance.Localizer.Has($"health.{key}.{part}"));
            Assert.True(Loc.Instance.Localizer.Has("fit." + key));
            Assert.NotEqual(int.MaxValue, HealthOrder.WeightOf(key));
        }
        _ = BatteryReport.Read(); // asks Windows; a PC without a battery has nothing to tell and must not fail
    }
}
