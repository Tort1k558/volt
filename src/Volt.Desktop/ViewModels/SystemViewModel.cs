using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Windows;
using Microsoft.Win32;
using Volt.Core.Localization;
using Volt.Core.Model;
using Volt.Desktop.Infrastructure;
using Volt.Windows.Inventory;

namespace Volt.Desktop.ViewModels;

public sealed record InfoRow(string Name, string Value, string Group = "hw.specs")
{
    public string? Target { get; init; }
    /// <summary>The part it is about, as <see cref="PartNotes"/> names them.</summary>
    public string Part { get; init; } = "";
    /// <summary>Never goes into anything that is handed on.</summary>
    public bool Private { get; init; }
    /// <summary>For the history: when it happened.</summary>
    public DateTime? At { get; init; }
    public string ReportLabel => Group == "hw.reference" ? $"{Loc.T(Group)} · {Name}" : Name;
}

public sealed class InfoSection(string title, string glyph, string key = "")
{
    public string Title { get; } = title;
    public string Key { get; } = key;
    public List<SlotTile> Slots { get; } = [];
    public string Glyph { get; } = glyph;
    public List<InfoRow> Rows { get; } = [];
    public void Link(string target, string name, string value, string part = "") => Rows.Add(new InfoRow(name, value) { Target = target, Part = part });
    public void Add(string name, string? value, string group = "hw.specs") { if (!string.IsNullOrWhiteSpace(value)) Rows.Add(new InfoRow(name.Trim(), value.Trim(), group)); }
}

public sealed partial class SystemViewModel : PageViewModel
{
    private bool _loading;
    private bool _loaded;
    private string _updated = "";

    public SystemViewModel(MainViewModel main) : base(main)
    {
        Source = Build;
        CopyValueCommand = new RelayCommand(value =>
        {
            if (value is not string text) return;
            try { Clipboard.SetText(text); }
            catch (System.Runtime.InteropServices.ExternalException) { Main.ShowBanner(Loc.T("hw.ioError")); }
        });
        ClearSearchCommand = new RelayCommand(() => Search = "");
        RefreshCommand = new RelayCommand(() => _ = LoadAsync(), () => !Loading);
        CopyCommand = new RelayCommand(Copy, () => Sections.Count > 0);
        SaveCommand = new RelayCommand(Save, () => Sections.Count > 0);
    }

    public ObservableCollection<InfoSection> Sections { get; } = [];
    public RelayCommand RefreshCommand { get; }
    public RelayCommand CopyCommand { get; }
    public RelayCommand SaveCommand { get; }
    public bool Loading { get => _loading; private set => Set(ref _loading, value); }
    public string Updated { get => _updated; private set => Set(ref _updated, value); }

    public override void OnShown()
    {
        if (!_loaded) _ = LoadAsync();
        else if (_software.Count == 0) _ = LoadSoftwareAsync();
    }

    public override void OnLanguageChanged()
    {
        if (_loaded) _ = LoadAsync();
        base.OnLanguageChanged();
    }

    internal async Task LoadAsync()
    {
        if (Loading) return;
        Loading = true;
        _ = LoadSoftwareAsync();
        try
        {
            var (sections, questions) = await Task.Run(Source);
            string? keep = _loaded ? Selected?.Key : null;
            Forget();
            Sections.Clear();
            foreach (var s in sections.Where(s => s.Rows.Count > 0)) Sections.Add(s);
            ApplySearch(keep);
            _loaded = true;
            foreach (var question in questions) _ = JudgeAsync(question, _round);
            Updated = Loc.F("system.updated", DateTime.Now.ToString("T", Loc.Instance.Localizer.Culture));
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex.GetType().Name);
            Main.ShowBanner(Loc.T("hw.error"));
        }
        finally
        {
            Loading = false;
            Raise(nameof(NoMatches));
        }
    }

    /// <summary>Everything on the page, for the report: the sections and what was found out about the parts.</summary>
    internal async Task<(List<InfoSection> Sections, List<HealthItem> Findings)> ForReportAsync()
    {
        var (sections, questions) = await Task.Run(Source);
        var found = new List<HealthItem>();
        foreach (var answer in questions.Select(q => q()).ToList())
            try { found.AddRange(await answer); } catch (Exception) { /* nothing is said about these parts then */ }
        return (sections, found);
    }

    /// <summary>
    /// A driver that has gone. Headphones and phones are called after their owner, and only the names of those still paired are known and
    /// can be cut out; so the names of former ones stay on this PC.
    /// </summary>
    internal static bool IsGone(Volt.Core.Analysis.ConfigChange change, ConfigSnapshot now) =>
        change.Category == "driver" && !now.Drivers.Any(d => d.Split('|')[0] == change.Item);

    /// <summary>
    /// A driver that has gone. Headphones and phones are called after their owner, and only the names of those still paired are known and
    /// can be cut out; so the names of former ones stay on this PC.
    /// </summary>
    internal static bool IsGone(Volt.Core.Analysis.ConfigChange change, ConfigSnapshot now) =>
        change.Category == "driver" && !now.Drivers.Any(d => d.Split('|')[0] == change.Item);

    /// <summary>What changed in the PC over time: differences between stored configurations, newest first, and Windows updates.</summary>
    private InfoSection BuildHistory()
    {
        var section = new InfoSection(Loc.T("history.title"), "\uE81C", "history");
        var culture = Loc.Instance.Localizer.Culture;
        var entries = new List<(DateTime When, string Name, string Value, bool Private, bool Change)>();
        try
        {
            var records = Services.Database.ConfigHistory();
            for (int i = 1; i < records.Count; i++)
            {
                var when = records[i].CapturedUtc.ToLocalTime();
                foreach (var c in Volt.Core.Analysis.ConfigHistory.Compare(records[i - 1].Snapshot, records[i].Snapshot))
                {
                    string change = c.Before.Length == 0 ? Loc.F("history.added", c.After)
                        : c.After.Length == 0 ? Loc.F("history.removed", c.Before)
                        : $"{c.Before} → {c.After}";
                    string label = c.Item is "CPU" or "Board" or "BIOS" or "RAM" or "Windows" ? Loc.T("history.cat." + c.Category) : $"{Loc.T("history.cat." + c.Category)}: {c.Item}";
                    entries.Add((when, $"{when.ToString("g", culture)} · {label}", change, IsGone(c, records[^1].Snapshot), true));
                }
            }
            if (records.Count > 0)
            {
                var first = records[0].CapturedUtc.ToLocalTime();
                entries.Add((first, first.ToString("g", culture), Loc.T("history.first"), false, false));
            }
        }
        catch (Exception) { /* no history yet */ }
        try
        {
            using var s = new System.Management.ManagementObjectSearcher(@"\\.\root\cimv2", "SELECT HotFixID, Description, InstalledOn FROM Win32_QuickFixEngineering");
            using var c = s.Get();
            foreach (System.Management.ManagementBaseObject o in c)
            {
                using (o)
                {
                    var date = DateTime.TryParse(o["InstalledOn"]?.ToString(), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d) ? d : DateTime.MinValue;
                    entries.Add((date, (date == DateTime.MinValue ? "—" : date.ToString("d", culture)) + " · " + Loc.T("history.update"),
                        $"{o["HotFixID"]} {o["Description"]}".Trim(), false, true));
                }
            }
        }
        catch (Exception) { }
        foreach (var e in entries.OrderByDescending(e => e.When).Take(80)) section.Rows.Add(new InfoRow(e.Name, e.Value) { Private = e.Private, At = e.Change ? e.When : null });
        if (section.Rows.Count == 0) section.Add(Loc.T("history.title"), Loc.T("history.empty"));
        return section;
    }

    /// <summary>Rebuilds the page if it was already shown (for example after a new configuration was recorded).</summary>
    public void RefreshIfLoaded()
    {
        if (_loaded) _ = LoadAsync();
    }

    /// <returns>The sections, and what is asked afterwards: whether the parts are all right and as fast as they can be.</returns>
    private (List<InfoSection> Sections, List<Func<Task<List<HealthItem>>>> Questions) Build()
    {
        var culture = Loc.Instance.Localizer.Culture;
        var snap = Services.Snapshot(refresh: true);
        List<DisplayInfo> displays = [];
        try { displays = Displays.Read(); } catch (Exception) { /* display enumeration is optional */ }
        var cpu = Services.Cpu(refresh: true);
        var os = ExtendedInventory.ReadOs();
        var security = ExtendedInventory.ReadSecurity();
        var devices = ExtendedInventory.ReadDevices();
        var events = ExtendedInventory.RecentHardwareEvents();
        string T(string key) => Loc.T(key);
        string B(long bytes) => ValueFormatter.Bytes(bytes, culture);
        string Yes(bool? v) => v switch { true => T("common.yes"), false => T("common.no"), null => T("common.unknown") };

        var list = new List<InfoSection>();

        var summary = new InfoSection(T("system.summary"), "\uE7F8", "summary");
        summary.Link("os", T("system.os"), $"{os.Name} {os.DisplayVersion} ({T("system.build")} {os.Build})", "os");
        summary.Link("cpu", T("system.cpu"), $"{cpu.Name} — " + (cpu.Cores > 0 ? $"{cpu.Cores} {T("system.cores")}, " : "") + $"{cpu.Threads} {T("system.threads")}");
        summary.Link("board", T("system.board"), $"{snap.Board.Manufacturer} {snap.Board.Product}".Trim() is { Length: > 0 } board0 ? board0 : T("common.unknown"));
        summary.Link("ram", T("system.ram"), $"{B(snap.RamTotalBytes)}" + (snap.RamModules.Count > 0 ? $" ({string.Join(" + ", snap.RamModules.Select(m => B(m.CapacityBytes)))}{(snap.RamModules.Max(m => m.ConfiguredSpeed) is > 0 and var speed ? $", {speed} MT/s" : "")})" : ""), "ram");
        foreach (var g in snap.Gpus) summary.Link("gpu", T("system.gpu"), $"{g.Name}, {B(g.DedicatedMemoryBytes)}", "gpu:" + g.Name);
        foreach (var d in snap.Disks) summary.Link("storage", T("system.disk"), $"{d.Model}, {B(d.SizeBytes)} {d.Interface} {d.MediaType}".Trim(), $"disk:{d.Number}");
        for (int i = 0; i < displays.Count; i++) summary.Link("display", T("system.display.model"), $"{displays[i].Name}, {displays[i].Current.Width}×{displays[i].Current.Height}, {displays[i].Current.RefreshHz} Hz", $"display:{i}");
        var batteries = ExtendedInventory.ReadBatteries();
        string Capacity(ExtendedInventory.BatteryInfo b) => Loc.F("system.battery.capacityValue", b.FullChargeMWh.ToString("N0", culture), b.DesignedMWh.ToString("N0", culture), b.WearPercent.ToString("0", culture));
        foreach (var b in batteries)
            summary.Link("battery", T("system.battery"), double.IsFinite(b.WearPercent) ? Capacity(b) : b.ChargePercent is { } left ? $"{T("system.battery.charge")}: {left} %" : b.Name, "battery");
        list.Add(summary);

        var proc = new InfoSection(T("system.cpu"), "\uE950", "cpu");
        proc.Add(T("system.model"), cpu.Name);
        proc.Add(T("system.vendor"), cpu.Vendor);
        proc.Add(T("system.identifier"), cpu.Identifier);
        proc.Add(T("system.socket"), cpu.Socket);
        proc.Add(T("system.coresThreads"), $"{(cpu.Cores > 0 ? cpu.Cores.ToString(culture) : "?")} / {cpu.Threads}" + (cpu.Sockets > 1 ? $" ({cpu.Sockets} {T("system.sockets")})" : ""));
        if (cpu.BaseMhz > 0) proc.Add(T("system.baseClock"), $"{cpu.BaseMhz} MHz");
        foreach (var c in cpu.Caches)
        {
            string type = c.Type switch { "Data" => T("system.cache.data"), "Instruction" => T("system.cache.instruction"), "Unified" => T("system.cache.unified"), _ => c.Type };
            proc.Add($"L{c.Level} {type}", $"{c.Count} × {B(c.SizeBytes)}, {(c.Associativity == 255 ? T("system.cache.full") : $"{c.Associativity}-way")}, {T("system.cache.line")} {c.LineSize} B");
        }
        proc.Add(T("system.features"), string.Join("  ", cpu.Features));
        list.Add(proc);

        var board = new InfoSection(T("system.boardBios"), "\uE9F9", "board");
        board.Add(T("system.manufacturer"), snap.Board.Manufacturer);
        board.Add(T("system.model"), snap.Board.Product);
        board.Add(T("system.biosVersion"), snap.Board.BiosVersion);
        board.Add(T("system.biosDate"), snap.Board.BiosDate);
        board.Add(T("system.firmware"), security.FirmwareType);
        list.Add(board);

        var ram = new InfoSection(T("system.ram"), "\uE964", "ram");
        ram.Add(T("system.total"), B(snap.RamTotalBytes));
        foreach (var m in snap.RamModules)
            ram.Add(m.Bank.Length > 0 && snap.RamModules.Count(x => x.Slot == m.Slot) > 1 ? $"{m.Slot} · {m.Bank}" : m.Slot, $"{B(m.CapacityBytes)}, {(m.ConfiguredSpeed > 0 ? $"{m.ConfiguredSpeed} MT/s" : T("common.unknown"))} — {m.Manufacturer} {m.PartNumber}".Trim());
        ram.Add(T("system.pagefile"), os.PageFileBytes > 0 ? B(os.PageFileBytes) : T("system.pagefile.auto"));
        list.Add(ram);

        var gpu = new InfoSection(T("system.gpu"), "\uE7F4", "gpu");
        foreach (var g in snap.Gpus)
        {
            gpu.Add(g.Name, $"{T("system.vram")}: {B(g.DedicatedMemoryBytes)}");
            gpu.Add("   " + T("system.driver"), $"{g.DriverVersion} ({g.DriverDate})");
        }
        foreach (var d in devices.Where(d => d.Category == "Display" && d.Detail.Length > 0)) gpu.Add("   " + T("system.mode"), d.Detail);
        list.Add(gpu);

        var storage = new InfoSection(T("system.storage"), "\uEDA2", "storage");
        foreach (var d in snap.Disks) storage.Add(d.Model, $"{B(d.SizeBytes)}, {d.Interface} {d.MediaType}".Trim().TrimEnd(','));
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
            storage.Add($"{T("system.volume")} {drive.Name.TrimEnd('\\')}", $"{drive.DriveFormat}, {B(drive.AvailableFreeSpace)} {T("system.free")} / {B(drive.TotalSize)}");
        list.Add(storage);

        var system = new InfoSection(T("system.os"), "\uE770", "os");
        system.Add(T("system.edition"), $"{os.Name} ({os.Edition})");
        system.Add(T("system.version"), os.DisplayVersion);
        system.Add(T("system.build"), os.Build);
        system.Add(T("system.arch"), snap.Os.Architecture);
        system.Add(T("system.installed"), os.InstallDate);
        system.Add(T("system.lastBoot"), os.LastBoot);
        system.Add(T("system.uptime"), $"{(int)os.Uptime.TotalDays} {T("system.days")} {os.Uptime:hh\\:mm}");
        system.Add(T("system.locale"), os.Locale);
        system.Add(T("system.powerplan"), snap.Conditions.PowerPlan);
        system.Add(T("system.power"), snap.Conditions.OnAcPower switch { true => T("report.acpower.ac"), false => T("report.acpower.battery"), null => T("report.acpower.unknown") });
        system.Add(T("system.display"), snap.Conditions.DisplayWidth > 0 ? $"{snap.Conditions.DisplayWidth}×{snap.Conditions.DisplayHeight}, {snap.Conditions.DisplayRefreshHz} Hz" : "");
        system.Add(".NET", os.DotNet);
        list.Add(system);

        if (batteries.Count > 0)
        {
            var bat = new InfoSection(T("system.battery"), "\uE83F", "battery");
            foreach (var b in batteries)
            {
                bat.Add(T("system.model"), b.Name);
                if (b.DesignedMWh > 0) bat.Add(T("system.battery.capacity"), Capacity(b));
                if (b.Cycles is { } c) bat.Add(T("system.battery.cycles"), c.ToString(culture));
                if (b.ChargePercent is { } p) bat.Add(T("system.battery.charge"), $"{p} %");
            }
            if (ExtendedInventory.ReadFlow() is { } flow && Math.Abs(flow.Watts) >= 1)
                bat.Add(T("system.battery.now"), Loc.F(flow.Watts > 0 ? "system.battery.charging" : flow.WeakCharger ? "system.battery.drainingPlugged" : "system.battery.draining", Math.Abs(flow.Watts).ToString("0", culture)));
            list.Add(bat);
        }

        var sec = new InfoSection(T("system.security"), "\uE72E", "security");
        sec.Add(T("system.firmware"), security.FirmwareType);
        sec.Add("Secure Boot", Yes(security.SecureBoot));
        sec.Add(T("system.vbs"), Yes(security.Vbs));
        sec.Add(T("system.hvci"), Yes(security.Hvci));
        sec.Add(T("system.hypervisor"), Yes(security.HypervisorPresent));
        sec.Add(T("system.virtualization"), Yes(cpu.Virtualization || cpu.Features.Contains("VT-x/AMD-V enabled")));
        sec.Add(T("system.elevated"), Yes(security.Elevated));
        sec.Add(T("system.kernelDriver"), Services.KernelDriverAvailable ? T("report.access.full") : T("report.access.limited"));
        list.Add(sec);

        var dev = new InfoSection(T("system.devices"), "\uE772", "devices");
        foreach (var d in devices.Where(d => d.Category is not ("Display" or "Audio" or "Network" or "Storage controller" or "USB controller")))
            dev.Add(Loc.Instance.Localizer.Has("device.cat." + d.Category) ? T("device.cat." + d.Category) : d.Category, d.Detail.Length > 0 ? $"{d.Name} — {d.Detail}" : d.Name);
        list.Add(dev);

        var ev = new InfoSection(T("system.events"), "\uE7BA", "events");
        if (events.Count == 0 && Volt.Windows.Crashes.CrashAnalyzer.LogBegins() is null) ev.Add(T("common.unknown"), T("system.events.unread"));
        else if (events.Count == 0) ev.Add(T("system.events.none"), T("system.events.noneDetail"));
        foreach (var (rule, count, last) in events)
            ev.Add(Loc.Instance.Localizer.Has(rule + ".title") ? T(rule + ".title") : rule, Loc.F("system.events.count", count, last.ToLocalTime().ToString("g", culture)));
        list.Add(ev);
        if (displays.Count > 0)
        {
            var mon = new InfoSection(T("system.displays"), "\uE7F4", "display");
            foreach (var d in displays)
            {
                mon.Add(T("system.display.model"), d.Name + (d.Primary ? " · " + T("system.display.primary") : ""));
                mon.Add(T("system.display.mode"), $"{d.Current.Width} × {d.Current.Height}, {d.Current.RefreshHz} Hz, {d.Current.BitsPerPixel} bit");
                mon.Add(T("system.display.rates"), string.Join(", ", d.RefreshRates.Select(r => r + " Hz")));
                mon.Add(T("system.display.maxMode"), $"{d.MaxResolution.Width} × {d.MaxResolution.Height}, {d.MaxResolution.RefreshHz} Hz");
                if (d.Color.Length > 0) mon.Add(T("system.display.color"), d.BitsPerChannel > 0 ? Loc.F("system.display.colorBits", d.Color, d.BitsPerChannel) : d.Color);
                mon.Add(T("system.display.adapter"), d.Adapter);
            }
            list.Add(mon);
        }
        AddHardware(list, snap, devices);
        list.Add(BuildHistory());
        return (list, [() => Task.Run(() => HealthCheck.OfParts(snap, displays)), AskDrives]);
    }

    private string AsText()
    {
        var sb = new StringBuilder();
        string[] bluetooth = Volt.Desktop.Services.PrivateData.BluetoothNames();
        sb.AppendLine($"Volt {Services_AppVersion()} — {Loc.T("nav.system")}");
        foreach (var s in Sections)
        {
            sb.AppendLine().AppendLine("== " + s.Title + " ==");
            foreach (var r in s.Rows.Where(r => !r.Private)) sb.AppendLine(Volt.Desktop.Services.PrivateData.Clean(Volt.Desktop.Services.PrivateData.Clean($"{r.ReportLabel}: {r.Value}", bluetooth)));
        }
        return sb.ToString();
    }

    private static string Services_AppVersion() => Volt.Desktop.Services.AppServices.AppVersion;

    private void Copy()
    {
        try { Clipboard.SetText(AsText()); Main.ShowBanner(Loc.T("system.copied")); }
        catch (Exception) { /* clipboard busy */ }
    }

    private void Save()
    {
        var dialog = new SaveFileDialog { Filter = "HTML|*.html|Text|*.txt", FileName = "volt-system.html" };
        if (dialog.ShowDialog() != true) return;
        string content = dialog.FileName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ? AsText() : AsHtml();
        try
        {
            File.WriteAllText(dialog.FileName, content, new UTF8Encoding(false));
            Main.ShowBanner(Loc.F("common.saved", dialog.FileName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Main.ShowBanner(Loc.T("hw.ioError"));
        }
    }

    private string AsHtml()
    {
        string[] bluetooth = Volt.Desktop.Services.PrivateData.BluetoothNames();
        string E(string s) => WebUtility.HtmlEncode(Volt.Desktop.Services.PrivateData.Clean(Volt.Desktop.Services.PrivateData.Clean(s, bluetooth)));
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html><html lang=\"").Append(E(Loc.Instance.Language)).Append("\"><head><meta charset=\"utf-8\"><title>Volt — ").Append(E(Loc.T("nav.system"))).Append("</title><style>")
          .Append(":root{color-scheme:light dark}body{font:14px/1.5 \"Segoe UI\",system-ui,sans-serif;max-width:960px;margin:24px auto;padding:0 16px}h2{border-bottom:1px solid #8888;padding-bottom:4px;margin-top:28px}table{border-collapse:collapse;width:100%}th,td{text-align:left;vertical-align:top;padding:3px 8px;border-bottom:1px solid #8884}th{width:32%;font-weight:600;opacity:.8}")
          .Append("</style></head><body><h1>Volt — ").Append(E(Loc.T("nav.system"))).Append("</h1><p>").Append(E(Updated)).Append("</p>");
        foreach (var s in Sections)
        {
            sb.Append("<h2>").Append(E(s.Title)).Append("</h2><table>");
            foreach (var r in s.Rows.Where(r => !r.Private)) sb.Append("<tr><th>").Append(E(r.ReportLabel)).Append("</th><td>").Append(E(r.Value)).Append("</td></tr>");
            sb.Append("</table>");
        }
        sb.Append("<p>").Append(E(Loc.T("report.privacy"))).Append("</p></body></html>");
        return sb.ToString();
    }
}
