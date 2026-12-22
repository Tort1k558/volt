using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Input;
using Volt.Core.Analysis;
using Volt.Desktop.Controls;
using Volt.Desktop.Infrastructure;
using Volt.Windows.Latency;

namespace Volt.Desktop.ViewModels;

public sealed record FreezeStep(string Name, string Role, string Glyph, bool Last);

/// <summary>One examined delay in words. Threads of one program are shown as one step.</summary>
public sealed class FreezeReport
{
    private sealed record Group(ChainKind Kind, string Program, string Detail, List<string> Path, double Ms);
    private static System.Globalization.CultureInfo Culture => Loc.Instance.Localizer.Culture;

    public FreezeReport(string program, bool frames, ChainResult result, TraceData data, DateTime at)
    {
        string Name(int thread) => data.Threads.TryGetValue(thread, out var o) && o.Name.Length > 0 ? Friendly(o.Name) : Loc.T("frz.unknownProgram");
        program = Friendly(program);
        var groups = result.Parts.Select(p =>
        {
            var path = new List<string>();
            foreach (int t in p.Path) if (Name(t) is var n && (path.Count == 0 || path[^1] != n)) path.Add(n);
            return new Group(p.Kind, path[^1], p.Kind == ChainKind.Queue && p.Detail.Length > 0 ? Friendly(p.Detail) : p.Detail, path, p.Ms);
        }).GroupBy(g => (g.Kind, g.Program, g.Detail, string.Join('>', g.Path))).Select(g => g.First() with { Ms = g.Sum(x => x.Ms) }).OrderByDescending(g => g.Ms).ToList();
        var main = groups[0];
        double share = main.Ms / result.Ms;
        bool other = main.Program != program;
        // A name is given only when it explains at least half of the delay.
        string key = share < 0.5 ? "mixed" : main.Kind switch
        {
            ChainKind.Cpu => other ? "other" : "self",
            ChainKind.Disk => other ? "diskOther" : "disk", ChainKind.Queue => "queue", ChainKind.Device => "device", ChainKind.Idle => "idle", _ => "unknown",
        };
        Kind = key is "other" or "disk" or "diskOther" or "queue" or "self" ? "warn" : "info";
        When = at.ToLocalTime().ToString("T", Culture);
        Title = Loc.F("frz.title." + key, program, main.Program, main.Kind == ChainKind.Disk ? FileName(main.Detail) : main.Detail);
        Summary = Loc.F(frames ? "frz.summary.frame" : "frz.summary.window", program, Ms(result.Ms), Ms(main.Ms));
        Advice = Loc.T("frz.advice." + (key == "diskOther" ? "other" : key));
        for (int i = 0; i < main.Path.Count; i++)
            Steps.Add(new(main.Path[i], Loc.T(i == 0 ? "frz.role.victim" : i < main.Path.Count - 1 ? "frz.role.waiting" : main.Kind == ChainKind.Cpu ? "frz.role.working" : "frz.role.waiting"), "\uE7C4", false));
        if (main.Kind is ChainKind.Disk or ChainKind.Queue or ChainKind.Device)
            Steps.Add(new(main.Kind == ChainKind.Disk ? FileName(main.Detail) : main.Kind == ChainKind.Queue ? (main.Detail.Length > 0 ? main.Detail : Loc.T("frz.unknownProgram")) : Loc.T("frz.kind.Device"),
                Loc.T("frz.role." + main.Kind), main.Kind switch { ChainKind.Disk => "\uEDA2", ChainKind.Queue => "\uE950", _ => "\uE823" }, true));
        else Steps[^1] = Steps[^1] with { Last = true };
        FilePath = main.Kind == ChainKind.Disk ? main.Detail : "";
        Segments = groups.GroupBy(g => (g.Kind, Who: g.Kind == ChainKind.Queue && g.Detail.Length > 0 ? g.Detail : g.Program)).Select(g => (g.Key, Ms: g.Sum(x => x.Ms)))
            .Where(g => g.Ms >= result.Ms * 0.02).OrderByDescending(g => g.Ms).Take(6)
            .Select(g => new ShareSegment($"{Loc.T("frz.kind." + g.Key.Kind)}: {g.Key.Who} — {Ms(g.Ms)}", g.Ms, Brush(g.Key.Kind))).ToList();
    }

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
    private static string Friendly(string name) => name switch
    {
        "MsMpEng.exe" => Loc.T("frz.name.defender"), "System" => "Windows", "dwm.exe" => Loc.T("frz.name.dwm"), "vmmemWSL" or "vmmem" => Loc.T("frz.name.wsl"),
        "SearchIndexer.exe" => Loc.T("frz.name.search"), _ => name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name,
    };
    private static string Brush(ChainKind kind) => kind switch
    {
        ChainKind.Cpu => "Line0Brush", ChainKind.Disk => "Line2Brush", ChainKind.Queue => "WarningBrush", ChainKind.Device => "Line3Brush", _ => "MutedTextBrush",
    };
}

/// <summary>"What froze?": the black box in memory and the explanation of the last freeze.</summary>
public sealed class FreezeViewModel : PageViewModel
{
    /// <summary>Shorter delays are hardly noticeable and happen all the time.</summary>
    private const double MinMs = 40;
    // Buffers of the system are never paged out, so their size matters.
    private readonly FlightRecorder _recorder = new(128);
    private string _status = "";
    private bool _busy, _hotkeyFailed;
    private DateTime _since;

    public FreezeViewModel(MainViewModel main) : base(main) =>
        CaptureCommand = new RelayCommand(() => _ = CaptureLastWindowAsync(), () => Recording && !Busy);

    public RelayCommand CaptureCommand { get; }
    public System.Collections.ObjectModel.ObservableCollection<FreezeReport> Reports { get; } = [];
    public bool HasReports => Reports.Count > 0;
    public bool NeedsAdmin => !Services.Elevated;
    public bool Recording => _recorder.Running;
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
            if (Enabled && !_recorder.Running) { _recorder.Start(); _since = DateTime.UtcNow; }
            else if (!Enabled) _recorder.Stop();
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
            var at = DateTime.UtcNow;
            double running = (at - _since).TotalSeconds;
            _since = at;
            var (report, kept, name) = await Task.Run(() =>
            {
                var data = _recorder.Dump(Path.GetTempPath()) ?? throw new InvalidOperationException(Loc.T("frz.off"));
                var chain = new WaitChain(data);
                string program = data.Threads.Values.FirstOrDefault(o => o.Process == process).Name ?? "";
                double seconds = (data.End - data.Start) / 1000;
                if (chain.LongestDelay(process, thread, MinMs) is not { } d) return ((FreezeReport?)null, seconds, program);
                return (new FreezeReport(program, chain.PresentsSteadily(process), chain.Explain(d.Thread, d.From, d.To), data, at), seconds, program);
            });
            string keptText = Math.Min(kept, Math.Max(running, 1)).ToString("0", Loc.Instance.Localizer.Culture);
            if (report is null) Status = Loc.F("frz.nothing", name, keptText);
            else
            {
                Reports.Insert(0, report);
                while (Reports.Count > 10) Reports.RemoveAt(Reports.Count - 1);
                Raise(nameof(HasReports));
                Status = Loc.F("frz.looked", keptText);
            }
            if (announce) Main.Tray?.Notify(report is null ? Status : report.Title);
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
        var data = new TraceData { Threads = new() { [1] = new(1, "SpaceExplorer.exe"), [2] = new(1, "SpaceExplorer.exe"), [3] = new(2, "MsMpEng.exe") } };
        Reports.Insert(0, new("SpaceExplorer.exe", true, new(1, 0, 212, [new(ChainKind.Disk, 171, 3, @"D:\Games\Space Explorer\data\textures.pak", [1, 2, 3]), new(ChainKind.Cpu, 26, 3, "", [1, 2, 3]), new(ChainKind.Cpu, 15, 1, "", [1])]), data, DateTime.UtcNow));
        Reports.Add(new("SpaceExplorer.exe", true, new(1, 0, 96, [new(ChainKind.Queue, 61, 1, "vmmemWSL", [1]), new(ChainKind.Cpu, 35, 1, "", [1])]), data, DateTime.UtcNow.AddMinutes(-4)));
        Raise(nameof(HasReports));
    }

    public void Shutdown() => _recorder.Dispose();

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int process);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(IntPtr window);
}
