using System.Collections.ObjectModel;
using Volt.Bench;
using Volt.Core.Localization;
using Volt.Desktop.Infrastructure;
using Volt.Windows.Inventory;

namespace Volt.Desktop.ViewModels;

public sealed record ModuleRow(string Slot, string Name, string Speed, string Note, bool Warn, bool Above);

/// <summary>Installed memory modules with their rated speed and the RAM test inside Windows.</summary>
public sealed class MemoryViewModel : PageViewModel
{
    private bool _loaded;
    private string _memStatus = "";
    private MemoryTest? _memTest;
    private int _memPasses = 4;
    private double _memShare = 0.8;

    public MemoryViewModel(MainViewModel main) : base(main)
    {
        StartMemCommand = new RelayCommand(StartMemTest, () => _memTest is null && !Main.Stress.AnyRunning);
        StopMemCommand = new RelayCommand(() => _memTest?.Stop(), () => _memTest is not null);
    }

    public RelayCommand StartMemCommand { get; }
    public RelayCommand StopMemCommand { get; }
    public ObservableCollection<ModuleRow> Modules { get; } = [];
    private static System.Globalization.CultureInfo Culture => Loc.Instance.Localizer.Culture;

    // ---- Memory test ----
    public int MemPasses { get => _memPasses; set => Set(ref _memPasses, Math.Clamp(value, 1, 100)); }
    public double MemShare { get => _memShare; set { if (Set(ref _memShare, Math.Clamp(value, 0.1, 0.9))) Raise(nameof(MemShareText)); } }
    public string MemShareText => Loc.F("oc.mem.share", (int)Math.Round(MemShare * 100));
    public string MemStatus { get => _memStatus; private set => Set(ref _memStatus, value); }
    public bool MemRunning => _memTest is not null;
    public double MemProgress { get; private set; }
    public ObservableCollection<string> MemErrors { get; } = [];

    public override void OnShown()
    {
        if (!_loaded) _ = LoadAsync();
    }

    public override bool TicksHidden => true;
    public override void OnTick()
    {
        if (_memTest is null) return;
        var s = _memTest.Status();
        MemProgress = s.Progress * 100;
        Raise(nameof(MemProgress));
        // The first few seconds say nothing about the rest.
        string left = s.Progress > 0.03 && s.Elapsed.TotalSeconds > 10 ? Loc.F("mem.left", Math.Max(1, (int)Math.Round(s.Elapsed.TotalMinutes * (1 - s.Progress) / s.Progress))) : Loc.T("mem.left.unknown");
        MemStatus = (s.Errors > 0 ? Loc.F("mem.running.errors", s.Errors.ToString("N0", Culture)) : Loc.T("mem.running")) + " " + left;
        RunDetail = Loc.F("oc.mem.running", s.Pass, MemPasses, Loc.T("oc.mem.test." + s.Test), ValueFormatter.Bytes(s.TestedBytes, Culture), s.Errors, s.Elapsed.ToString(@"h\:mm\:ss"));
    }

    private string _runDetail = "";
    public string RunDetail { get => _runDetail; private set => Set(ref _runDetail, value); }
    public bool MemIdle => !MemRunning;

    // ---- answer ----
    private sealed record Saved(long errors, long bytesTested, double minutes = 0, long memory = 0);
    private (DateTime At, Saved Run)? _last;
    public bool HasAnswer => _last is not null && !MemRunning;
    public string AnswerKind => _last?.Run.errors > 0 ? "bad" : "ok";
    public string AnswerBadge => _last is not { } l ? "" : Loc.T(l.Run.errors > 0 ? "mem.badge.bad" : "mem.badge.ok");
    public string AnswerTitle => _last is not { } l ? "" : l.Run.errors > 0 ? Loc.F("mem.answer.bad", l.Run.errors.ToString("N0", Culture)) : Loc.T("mem.answer.ok");
    public string AnswerText => _last is not { } l ? "" : (l.Run.errors > 0 ? Loc.T("mem.answer.bad.text") : l.Run.minutes >= 25 ? Loc.T("mem.answer.ok.long") : Loc.T("mem.answer.ok.short"))
        + " " + Loc.F("mem.when", l.At.ToLocalTime().ToString("g", Culture), ValueFormatter.Bytes(l.Run.bytesTested, Culture)) + (l.Run.minutes >= 1 ? " " + Loc.F("mem.minutes", l.Run.minutes.ToString("0", Culture)) : "");
    public IReadOnlyList<string> Steps => _last?.Run.errors > 0 ? (Modules.Any(m => m.Above) ? [Loc.T("mem.step.speed"), Loc.T("mem.step.single"), Loc.T("mem.step.slot"), Loc.T("mem.step.replace")]
        : [Loc.T("mem.step.xmp"), Loc.T("mem.step.single"), Loc.T("mem.step.slot"), Loc.T("mem.step.replace")]) : [];
    public bool HasErrors => MemErrors.Count > 0;

    private void LoadLast()
    {
        try
        {
            var run = Services.Database.ListRuns(MemoryRunKind).OrderByDescending(r => r.StartedUtc).FirstOrDefault();
            _last = run is not null && System.Text.Json.JsonSerializer.Deserialize<Saved>(run.Json) is { } s ? (run.StartedUtc, s) : null;
        }
        catch (Exception) { _last = null; }
        RaiseAnswer();
    }
    private void RaiseAnswer() { foreach (string p in new[] { nameof(MemIdle), nameof(HasAnswer), nameof(AnswerKind), nameof(AnswerBadge), nameof(AnswerTitle), nameof(AnswerText), nameof(Steps), nameof(HasErrors) }) Raise(p); }

    /// <summary>A made-up failure for design checks.</summary>
    public void ShowExample() { _last = (DateTime.UtcNow, new(14, 61L << 30, 42)); MemErrors.Add("0x1A2B3C40  4711 → 4731  bit 5"); RaiseAnswer(); }

    private async Task LoadAsync()
    {
        _loaded = true;
        LoadLast();
        var modules = await Task.Run(MemoryModules.Read);
        Modules.Clear();
        foreach (var m in modules)
        {
            string note = m.RatedMts is null ? Loc.T("oc.mem.unknownRating")
                : m.AboveRating ? Loc.F("oc.mem.above", m.RatedMts)
                : m.BelowRating ? Loc.F("oc.mem.below", m.RatedMts)
                : Loc.F("oc.mem.atRating", m.RatedMts);
            Modules.Add(new ModuleRow(m.Slot, $"{m.Manufacturer} {m.PartNumber} · {ValueFormatter.Bytes(m.CapacityBytes, Culture)} DDR{m.DdrGeneration}",
                $"{m.ConfiguredMts} MT/s", note, m.AboveRating || m.BelowRating, m.AboveRating));
        }
        RaiseAnswer();
    }

    public override void OnLanguageChanged()
    {
        if (_loaded) _ = LoadAsync();
        base.OnLanguageChanged();
    }

    /// <summary>A test must not outlive the window: it holds most of the memory.</summary>
    public void Shutdown() => _memTest?.Dispose();

    public const string MemoryRunKind = "memtest";
    private DateTime _memStartedUtc;

    private void StartMemTest()
    {
        if (!Confirm.Ask(Loc.T("oc.mem.confirm"))) return;
        MemErrors.Clear();
        try
        {
            long free = FreeMemory();
            _memTest = new MemoryTest(new MemoryTestOptions { Passes = MemPasses, Share = MemShare });
            _memTest.Stopped += reason => Ui(() => OnMemStopped(reason));
            _memStartedUtc = DateTime.UtcNow;
            _memTest.Start(free);
            MemStatus = Loc.F("oc.mem.allocated", ValueFormatter.Bytes(_memTest.AllocatedBytes, Culture), ValueFormatter.Bytes(_memTest.Status().LockedBytes, Culture));
        }
        catch (Exception ex)
        {
            _memTest?.Dispose();
            _memTest = null;
            MemStatus = Loc.F("oc.mem.failed", ex.Message);
        }
        Raise(nameof(MemRunning));
        RaiseAnswer();
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    private void OnMemStopped(string reason)
    {
        if (_memTest is null) return;
        var s = _memTest.Status();
        foreach (var e in s.Recent.Take(20))
            MemErrors.Add(Loc.F("oc.mem.error", Loc.T("oc.mem.test." + e.Test), e.Offset, e.Expected, e.Actual, string.Join(",", BitsOf(e.Flipped))));
        string bits = s.BitCounts.Count == 0 ? "" : " " + Loc.F("oc.mem.bits", string.Join(", ", s.BitCounts.OrderByDescending(kv => kv.Value).Take(8).Select(kv => $"{kv.Key} ×{kv.Value}")));
        MemStatus = (s.Errors == 0 && reason == "done"
            ? Loc.F("oc.mem.passed", ValueFormatter.Bytes(s.TestedBytes, Culture), s.Elapsed.ToString(@"h\:mm\:ss"))
            : s.Errors > 0 ? Loc.F("oc.mem.failedErrors", s.Errors) + bits
            : Loc.F("oc.mem.stopped", ValueFormatter.Bytes(s.TestedBytes, Culture))) ;
        // A run without errors counts only when it went to the end.
        if (s.Errors > 0 || reason == "done")
            try
            {
                Services.Database.SaveRun(MemoryRunKind, _memStartedUtc, MemStatus, System.Text.Json.JsonSerializer.Serialize(new { format = "volt-memtest", schema = 1, errors = s.Errors, bytesTested = s.TestedBytes, minutes = s.Elapsed.TotalMinutes, memory = _memTest.AllocatedBytes }));
            }
            catch (Exception) { /* history is optional */ }
        _memTest.Dispose();
        _memTest = null;
        MemProgress = 0;
        RunDetail = "";
        // With a result the answer card says it; otherwise the line tells why there is none.
        if (s.Errors > 0 || reason == "done") { MemStatus = ""; LoadLast(); }
        Raise(nameof(MemProgress));
        Raise(nameof(MemRunning));
        RaiseAnswer();
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct MemoryStatus { public uint Length, Load; public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirtual, AvailVirtual, AvailExtended; }
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    private static long FreeMemory()
    {
        var s = new MemoryStatus { Length = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MemoryStatus>() };
        return GlobalMemoryStatusEx(ref s) ? (long)s.AvailPhys : 4L << 30;
    }

    private static IEnumerable<int> BitsOf(ulong v) => Enumerable.Range(0, 64).Where(b => (v >> b & 1) != 0);
}
