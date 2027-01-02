using Volt.Windows.Inventory;

namespace Volt.Desktop.ViewModels;

/// <summary>
/// The button of a finding: the place where it is put right, not merely a page about the same subject. A finding whose advice needs
/// hands, a screwdriver or the BIOS has none.
/// </summary>
/// <param name="TitleKey">Key of the text on the button.</param>
/// <param name="Target">"nav.…" for a page, "startup" or "pagefile" for a place on one, "access" for the rights of Volt; anything else is opened by Windows.</param>
public sealed record HealthAction(string TitleKey, string Target)
{
    private static HealthAction Page(string key) => new(key, key);
    private static readonly HealthAction Updates = new("health.open.update", "ms-settings:windowsupdate"), Services = new("health.open.services", "services.msc"),
        Devices = new("health.open.devices", "devmgmt.msc"), PageFile = new("opt.tab.pagefile", "pagefile");

    public static HealthAction? Of(HealthItem i) => i.Level == HealthLevel.Ok ? null : i.Key switch
    {
        "access.admin" => new("overview.restartAdmin", "access"),
        "temp.unavailable" => new("health.open.sensors", "access"),
        "disk.lowSpace" or "update.space" => Page("nav.space"),
        "usb.size" or "link.rest" => Page("nav.diskspeed"),
        "disk.failing" or "disk.grown" or "disk.errors" or "disk.cable" or "disk.settled" or "disk.silent" => Page("nav.disks"),
        "devices.problems" or "gpudriver.none" or "gpudriver.old" or "update.driver" or "kernel.driver" => Page("nav.drivers"),
        "ram.slow" or "ram.above" or "ram.aboveCrashes" => Page("nav.memory"),
        "boot.slow" => new("opt.tab.startup", "startup"),
        "pagefile.off" or "memory.shortSmall" => PageFile,
        "power.saver" or "battery.sleep" => new("health.open.power", "ms-settings:powersleep"),
        "display.lowRefresh" => new("health.open.display", "ms-settings:display-advanced"),
        "wake.timer" => new("health.open.plan", "powercfg.cpl"),
        "wake.network" or "wake.device" => Devices,
        "log.unread" or "update.service" or "print.disabled" or "print.stopped" => Services,
        "update.other" => new("health.open.troubleshoot", "ms-settings:troubleshoot"),
        "update.newer" => null,
        "reboot.pending" => Updates,
        _ when i.Key.StartsWith("update.", StringComparison.Ordinal) => Updates,
        _ when i.Key.StartsWith("print.", StringComparison.Ordinal) => new("health.open.printers", "ms-settings:printers"),
        _ when i.Key.StartsWith("crash.", StringComparison.Ordinal) => Page("nav.crashes"),
        _ when i.Key.StartsWith("gpu.lost.", StringComparison.Ordinal) => Page("nav.overclock"),
        "temp.cpuHigh" or "temp.cpuLimit" or "temp.gpuHigh" or "temp.diskHigh" or "temp.diskLimit" => Page("nav.sensors"),
        _ => null,
    };

    /// <summary>These pages explain the finding themselves. All others are explained in the list of checks, so Home leads there first.</summary>
    public static string HomeTarget(HealthItem i) => Of(i)?.Target is ("nav.crashes" or "nav.space" or "nav.disks" or "nav.overclock") and var page ? page : i.Key == "devices.problems" ? "nav.drivers" : "nav.health";
}
