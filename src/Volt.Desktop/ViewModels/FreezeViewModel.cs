using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Input;
using Volt.Core.Analysis;
using Volt.Desktop.Controls;
using Volt.Desktop.Infrastructure;

namespace Volt.Desktop.ViewModels;

public sealed record FreezeStep(string Name, string Role, string Glyph, bool Last) : SpokenRecord;

/// <summary>One examined delay in words. Threads of one program are shown as one step.</summary>
public sealed class FreezeReport
{
    private static System.Globalization.CultureInfo Culture => Loc.Instance.Localizer.Culture;

    public FreezeReport(FreezeFinding f, DateTime at)
    {
        string program = Friendly(f.Program), culprit = Friendly(f.Culprit), file = FileName(f.Detail);
        Kind = f.Key is "other" or "disk" or "diskOther" or "diskBusy" or "paging" or "queue" or "driver" or "self" ? "warn" : "info";
        var local = at.ToLocalTime();
        When = local.Date == DateTime.Today ? local.ToString("T", Culture) : local.ToString("g", Culture);
        Title = Verdict(f);
        Summary = Loc.F(f.Frame ? "frz.summary.frame" : "frz.summary.window", program, Ms(f.TotalMs), Ms(f.MainMs));
        Advice = AdviceFor(f);
        var kind = f.Parts.Count > 0 ? f.Parts[0].Kind : ChainKind.Unknown;
        for (int i = 0; i < f.Path.Count; i++)
            Steps.Add(new(Friendly(f.Path[i]), Loc.T(i == 0 ? "frz.role.victim" : i < f.Path.Count - 1 || kind != ChainKind.Cpu ? "frz.role.waiting" : "frz.role.working"), "\uE7C4", false));
        if (f.Key is "disk" or "diskOther") Steps.Add(new(file, Loc.T("frz.role.Disk"), "\uEDA2", true));
        else if (f.Key == "diskBusy") Steps.Add(new(culprit, Loc.T("frz.role.DiskBusy"), "\uEDA2", true));
        else if (f.Key == "paging") Steps.Add(new(Loc.T("frz.kind.Paging"), Loc.T("frz.role.Disk"), "\uEDA2", true));
        else if (f.Key is "queue" or "driver") Steps.Add(new(culprit, Loc.T("frz.role.Queue"), "\uE950", true));
        else if (f.Key == "device") Steps.Add(new(Loc.T("frz.kind.Device"), Loc.T("frz.role.Device"), "\uE823", true));
        else if (Steps.Count > 0) Steps[^1] = Steps[^1] with { Last = true };
        FilePath = f.Detail;
        Segments = f.Parts.Select(p => new ShareSegment($"{Loc.T("frz.kind." + p.Kind)}: {Friendly(p.Who)} — {Ms(p.Ms)}", p.Ms, Brush(p.Kind))).ToList();
    }

    // Parts of Windows that work for other drivers are not the ones to update.
    public static string Verdict(FreezeFinding f) => Loc.F("frz.title." + f.Key + (f.Detail.Length == 0 && (f.Key is "disk" or "diskOther") ? ".noFile" : f.Key != "driver" ? "" : f.Culprit.Length == 0 ? ".unknown" : DriverDelays.IsCarrier(f.Culprit) ? ".through" : ""),
        f.Program.Length == 0 ? Loc.T("frz.aProgram") : Friendly(f.Program), Who(f), f.Key == "queue" ? Who(f) : FileName(f.Detail));
    /// <summary>"" when nobody is known: then the text has a sentence without a name.</summary>
    private static string Who(FreezeFinding f) => f.Culprit.Length == 0 ? "" : Friendly(f.Culprit);

    /// <summary>
    /// What a person can do about it. "Close this program" is no help for a part of Windows: some of them cannot be closed, and the
    /// antivirus should not be.
    /// </summary>
    public static string AdviceFor(FreezeFinding f) => f.Key switch
    {
        "paging" => PagingAdvice(f.Culprit),
        "driver" when f.Culprit.Length == 0 => Loc.T("frz.advice.driver.unknown"),
        "driver" => Loc.T("dpc.advice." + DriverDelays.KindOf(f.Culprit)),
        "other" or "diskOther" or "queue" when f.Culprit.Length == 0 => Loc.T("frz.advice.someone"),
        "self" when !f.Drivers => Loc.T("frz.advice.self.unsure"),
        _ when f.Blames && PartOfWindows(f.Culprit) is { } part => Loc.T("frz.advice.part." + part),
        "diskBusy" => Loc.F("frz.advice.diskBusy", Who(f)),
        _ => Loc.T("frz.advice." + (f.Key == "diskOther" ? "other" : f.Key)),
    };

    /// <summary>Who takes the most memory is worth closing only when it can be closed: not the antivirus or another part of Windows.</summary>
    internal static string PagingAdvice(string hungry) => hungry.Length == 0 ? Loc.T("stut.advice.Paging") : PartOfWindows(hungry) switch
    {
        null => Loc.F("frz.advice.paging.named", Friendly(hungry)), "wsl" => Loc.T("frz.advice.part.wsl"), _ => Loc.T("stut.advice.Paging"),
    };

    /// <summary>Which advice fits a program that belongs to Windows; null for all others.</summary>
    internal static string? PartOfWindows(string name) => name.ToLowerInvariant() switch
    {
        "msmpeng.exe" => "defender", "system" or "registry" or "memcompression" or "secure system" or "csrss.exe" or "svchost.exe" or "services.exe" or "lsass.exe" or "wininit.exe" or "winlogon.exe" or "smss.exe"
            or "audiodg.exe" or "fontdrvhost.exe" or "wmiprvse.exe" or "sihost.exe" or "explorer.exe" => "system", "dwm.exe" => "dwm",
        "searchindexer.exe" or "searchprotocolhost.exe" or "searchfilterhost.exe" => "search",
        "tiworker.exe" or "trustedinstaller.exe" or "mousocoreworker.exe" or "wuauclt.exe" or "dism.exe" or "dismhost.exe" or "compattelrunner.exe" => "update",
        "vmmem" or "vmmemwsl" => "wsl", _ => null,
    };

    public string When { get; }
    public string Title { get; }
    public string Summary { get; }
    public string Advice { get; }
    public string Kind { get; }
    public string FilePath { get; }
    public List<FreezeStep> Steps { get; } = [];
    public List<ShareSegment> Segments { get; }

    private static string Ms(double ms) => ms >= 1000 ? Loc.F("frz.s", (ms / 1000).ToString("0.0", Culture)) : Loc.F("frz.ms", ms.ToString("0", Culture));
    private static string FileName(string path) => path.Length == 0 ? Loc.T("frz.someFile") : Path.GetFileName(path) is { Length: > 0 } n ? n : path;
    public static string Friendly(string name) => name switch
    {
        "" => Loc.T("frz.unknownProgram"),
        "MsMpEng.exe" => Loc.T("frz.name.defender"), "System" => "Windows", "dwm.exe" => Loc.T("frz.name.dwm"), "vmmemWSL" or "vmmem" => Loc.T("frz.name.wsl"),
        "SearchIndexer.exe" => Loc.T("frz.name.search"), "explorer.exe" or "Explorer.EXE" => Loc.T("frz.name.explorer"), _ => name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name,
    };
    private static string Brush(ChainKind kind) => kind switch
    {
        ChainKind.Cpu => "Line0Brush", ChainKind.Disk or ChainKind.DiskBusy => "Line2Brush", ChainKind.Queue or ChainKind.Driver => "WarningBrush", ChainKind.Device => "Line3Brush", _ => "MutedTextBrush",
    };
}

/// <summary>"What froze?": the black box in memory and the explanation of the last freeze.</summary>
public sealed class FreezeViewModel : PageViewModel
{
    private string _status = "";
    private bool _busy, _hotkeyFailed;

    public FreezeViewModel(MainViewModel main) : base(main)
    {
        CaptureCommand = new RelayCommand(() => _ = CaptureLastWindowAsync(), () => Recording && !Busy);
        Services.BlackBox.Found += _ => Ui(() => { if (_loaded) Load(); });
    }

    private bool _loaded;
    public override void OnShown() => Load();

    private void Load()
    {
        _loaded = true;
        Reports.Clear();
        foreach (var row in Services.Database.ListFreezes(null).Take(20)) Reports.Add(new(row.Finding, row.AtUtc));
        Raise(nameof(HasReports));
        Raise(nameof(Recording));
        Raise(nameof(StateText));
        Raise(nameof(HangsText));
        _ = LoadHangsAsync();
    }

    private IReadOnlyList<(string App, int Count, DateTime LastUtc)> _hangs = [];
    private async Task LoadHangsAsync()
    {
        _hangs = await Task.Run(() => Volt.Windows.Crashes.AppCrashes.Hangs(30));
        Raise(nameof(HangsText));
    }
    public string HangsText => TextOf(_hangs, watching: Recording || NeedsAdmin);
    /// <summary>What Windows itself has noted. Why they hung it does not know; that is what the switch here is for.</summary>
    internal static string TextOf(IReadOnlyList<(string App, int Count, DateTime LastUtc)> hangs, bool watching) => hangs.Count == 0 ? "" :
        Loc.F("frz.hangs", string.Join("; ", hangs.Take(3).Select(h => Loc.F("frz.hangs.one", FreezeReport.Friendly(h.App), h.Count, h.LastUtc.ToLocalTime().ToString("d", Loc.Instance.Localizer.Culture)))))
        + (watching ? "" : " " + Loc.T("frz.hangs.switch"));

    public RelayCommand CaptureCommand { get; }
    public System.Collections.ObjectModel.ObservableCollection<FreezeReport> Reports { get; } = [];
    public bool HasReports => Reports.Count > 0;
    public bool NeedsAdmin => !Services.Elevated;
    public bool Recording => Services.BlackBox.Running;
    public bool Busy { get => _busy; private set { if (Set(ref _busy, value)) CommandManager.InvalidateRequerySuggested(); } }
    public string Status { get => _status; private set => Set(ref _status, value); }
    public string StateText => NeedsAdmin ? Loc.T("frz.needsAdmin") : !Recording ? Loc.T("frz.off") : Loc.T(_hotkeyFailed ? "frz.onNoKey" : "frz.on");
    public bool HotkeyFailed { set { _hotkeyFailed = value; Raise(nameof(StateText)); } }

    public bool Enabled
    {
        get => Services.Settings.BlackBox && Services.Elevated;
        set
        {
            Services.Settings.BlackBox = value;
            Services.Settings.Save();
            Apply();
        }
    }

    /// <summary>Starts or stops the recording according to the setting.</summary>
    public void Apply()
    {
        Status = "";
        try
        {
            Services.BlackBox.Apply();
        }
        catch (Exception ex) { Status = Loc.F("frz.failed", ex.Message); }
        foreach (string p in new[] { nameof(Enabled), nameof(Recording), nameof(StateText) }) Raise(p);
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>The hotkey: the program in front is the one that froze.</summary>
    public Task CaptureForegroundAsync()
    {
        IntPtr window = GetForegroundWindow();
        int thread = (int)GetWindowThreadProcessId(window, out int process);
        return CaptureAsync(process, thread, announce: true);
    }

    /// <summary>The button on the page: Volt itself is in front, so the window right behind it is meant.</summary>
    private Task CaptureLastWindowAsync()
    {
        for (IntPtr w = GetForegroundWindow(); w != IntPtr.Zero; w = GetWindow(w, 2))
        {
            int thread = (int)GetWindowThreadProcessId(w, out int process);
            if (process != Environment.ProcessId && IsWindowVisible(w) && !IsIconic(w) && GetWindowTextLength(w) > 0) return CaptureAsync(process, thread, announce: false);
        }
        return Task.CompletedTask;
    }

    private async Task CaptureAsync(int process, int thread, bool announce)
    {
        if (Busy) return;
        if (!Recording) { if (announce) Main.Tray?.Notify(Loc.T("frz.notRecording")); return; }
        Busy = true;
        Status = Loc.T("frz.reading");
        try
        {
            var (finding, kept, name) = await Task.Run(() => Services.BlackBox.Explain(process, thread));
            string keptText = kept.ToString("0", Loc.Instance.Localizer.Culture);
            Status = finding is null ? Loc.F("frz.nothing", FreezeReport.Friendly(name), keptText) : Loc.F("frz.looked", keptText);
            if (announce) Main.Tray?.Notify(finding is null ? Status : FreezeReport.Verdict(finding));
        }
        catch (Exception ex) { Status = Loc.F("frz.failed", ex.Message); }
        finally
        {
            Busy = false;
            Raise(nameof(Recording));
            Raise(nameof(StateText));
        }
    }

    /// <summary>A made-up freeze for design checks; no trace is recorded.</summary>
    public void ShowExample()
    {
        Reports.Insert(0, new(new("diskOther", "SpaceExplorer.exe", "MsMpEng.exe", @"D:\Games\Space Explorer\data\textures.pak", ["SpaceExplorer.exe", "MsMpEng.exe"], 212, 171, true,
            [new(ChainKind.Disk, "MsMpEng.exe", 171), new(ChainKind.Cpu, "MsMpEng.exe", 26), new(ChainKind.Cpu, "SpaceExplorer.exe", 15)]), DateTime.UtcNow));
        Reports.Add(new(new("queue", "explorer.exe", "vmmemWSL", "", ["explorer.exe"], 2140, 1600, false, [new(ChainKind.Queue, "vmmemWSL", 1600), new(ChainKind.Cpu, "explorer.exe", 540)]), DateTime.UtcNow.AddMinutes(-4)));
        Raise(nameof(HasReports));
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int process);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(IntPtr window);
}
