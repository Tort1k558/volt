using Volt.Desktop.Infrastructure;
using Volt.Windows.Inventory;

namespace Volt.Desktop.ViewModels;

/// <summary>A device that does not work: what it is, what Windows means by its number, what to do, and where its driver is.</summary>
public sealed class DriverCard(DriverEntry entry, PcMaker? pc) : SpokenItem
{
    /// <summary>With these another driver helps; the others need a restart, a switch or a screwdriver.</summary>
    private static readonly int[] WantsDriver = [1, 3, 10, 18, 19, 28, 31, 32, 37, 39, 43, 48, 52];

    public DriverEntry Entry { get; } = entry;
    private string Kind => Entry.Identity.Kind.Length > 0 ? Loc.T("drivers.kind." + Entry.Identity.Kind) : "";
    public string Title => DeviceTitle(Entry);
    internal static string DeviceTitle(DriverEntry e) => !e.Device.Contains('\\') ? e.Device : e.Identity is { Model: "", Maker.Length: > 0, Kind.Length: > 0 } part ? $"{part.Maker}: {Loc.T("drivers.kind." + part.Kind)}" : e.Identity.Name.Length > 0 ? e.Identity.Name
        : e.Identity.Kind.Length > 0 ? Loc.T("drivers.kind." + e.Identity.Kind) : Loc.T("drivers.unknown");

    /// <summary>Maker and kind, as far as the title does not say it already.</summary>
    public string What => string.Join(" · ", new[] { Entry.Identity.Name, Kind }.Where(s => s.Length > 0 && !Title.Contains(s, StringComparison.Ordinal)));
    public bool HasWhat => What.Length > 0;
    public string Problem => new DriverRow(Entry).Problem;
    public string Todo => Loc.T(Loc.Instance.Localizer.Has($"drivers.do.{Entry.ProblemCode}") ? $"drivers.do.{Entry.ProblemCode}" : "drivers.do.other");

    private bool OfUsb => Entry.Ids.Any(i => i.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase));
    /// <summary>A stick or a printer has a maker of its own; everything inside of the PC is the business of the maker of the PC.</summary>
    private string Place => OfUsb && Entry.Identity.Maker.Length > 0 ? Loc.F("drivers.place.device", Entry.Identity.Maker)
        : pc is null ? Loc.T("drivers.place.unknown") : pc.Model.Length > 0 ? Loc.F("drivers.place.pc", pc.Name, pc.Model) : Loc.F("drivers.place.device", pc.Name);
    public string Look => WantsDriver.Contains(Entry.ProblemCode) ? Loc.F("drivers.look." + DeviceNames.PackageOf(Entry.Identity, Entry.Ids), Place) : "";
    public bool HasLook => Look.Length > 0;

    public string Page => HasLook && !(OfUsb && Entry.Identity.Maker.Length > 0) ? pc?.Page ?? "" : "";
    public bool HasPage => Page.Length > 0;
    public string PageTitle => Loc.F("drivers.makerPage", pc?.Name ?? "");
    /// <summary>For a search or a forum; without the last part, which may be a serial number, and without the address of a Bluetooth device.</summary>
    public string Code => DriverInventory.WithoutAddress(Entry.Ids.Count > 0 ? Entry.Ids[0] : Entry.Device);
    public string Name => $"{Title}. {Problem}";
}
