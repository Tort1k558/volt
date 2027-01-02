using Volt.Desktop.Infrastructure;
using Volt.Windows.Inventory;
using static Volt.Windows.Inventory.ExtendedInventory;

namespace Volt.Desktop.ViewModels;

/// <summary>"How long does it last, is it worn, and why is it empty in the morning?"</summary>
internal static class BatterySection
{
    internal static string Time(double hours)
    {
        int minutes = (int)Math.Round(hours * 60);
        return Loc.F("system.battery.time", minutes / 60, (minutes % 60).ToString("00", System.Globalization.CultureInfo.InvariantCulture));
    }

    internal static string Capacity(BatteryInfo b)
    {
        var c = Loc.Instance.Localizer.Culture;
        if (b.Relative) return Loc.F("system.battery.wearOnly", b.WearPercent.ToString("0", c));
        return Loc.F("system.battery.capacityValue", b.FullChargeMWh.ToString("N0", c), b.DesignedMWh.ToString("N0", c), b.WearPercent.ToString("0", c));
    }

    public static InfoSection Of(IReadOnlyList<BatteryInfo> batteries, BatteryFlow? flow, BatteryReport? report)
    {
        var c = Loc.Instance.Localizer.Culture;
        var bat = new InfoSection(Loc.T("system.battery"), "\uE83F", "battery");
        foreach (var b in batteries)
        {
            bat.Add(Loc.T("system.model"), b.Name);
            if (double.IsFinite(b.WearPercent)) bat.Add(Loc.T("system.battery.capacity"), Capacity(b));
            else bat.Add(Loc.T("system.battery.capacity"), b is { FullChargeMWh: > 0, Relative: false } ? Loc.F("system.battery.noWear", b.FullChargeMWh.ToString("N0", c)) : Loc.T("system.battery.wearUnknown"));
            if (b.Cycles is { } n) bat.Add(Loc.T("system.battery.cycles"), n.ToString(c));
            if (b.ChargePercent is { } p) bat.Add(Loc.T("system.battery.charge"), $"{p} %");
        }
        if (HeldAt(batteries, flow) is { } held) bat.Add(Loc.T("system.battery.now"), Loc.F("system.battery.held", held));
        else if (flow is not null && Math.Abs(flow.Watts) >= 1)
        {
            string now = Loc.F(flow.Watts > 0 ? "system.battery.charging" : flow.WeakCharger ? "system.battery.drainingPlugged" : "system.battery.draining", Math.Abs(flow.Watts).ToString("0", c));
            if (flow.HoursLeft is { } left) now += ", " + Loc.F("system.battery.left", Time(left));
            bat.Add(Loc.T("system.battery.now"), now);
        }
        if (report?.HoursInUse is { } use)
        {
            double design = batteries.Sum(b => (double)b.DesignedMWh), full = batteries.Sum(b => (double)b.FullChargeMWh);
            // What was used stays the same; a new battery only holds more of it.
            bat.Add(Loc.T("system.battery.lasts"), design > full * 1.1 && full > 0 && batteries.All(b => double.IsFinite(b.WearPercent)) ? Loc.F("system.battery.lastsNew", Time(use), Time(use * design / full)) : Time(use));
        }
        if (report?.Sleeps is [.., var last])
            bat.Add(Loc.T("system.battery.sleep"), Loc.F("system.battery.sleepValue", last.LostPercent.ToString("0", c), Time(last.Hours), last.PerHour.ToString("0.0", c)));
        return bat;
    }
}
