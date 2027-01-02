using System.Collections.ObjectModel;
using Volt.Bench;
using Volt.Core.Localization;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.Services;
using Volt.Windows.Inventory;

namespace Volt.Desktop.ViewModels;

public sealed record ModuleRow(string Slot, string Name, string Speed, string Note, bool Warn, bool Above) : SpokenRecord;

/// <summary>One line of "Your tests".</summary>
public sealed class TrialRow(string when, string speed, string slots, string result, string kind) : ObservableObject
{
    public string When => when;
    public string Speed => speed;
    public string Slots => slots;
    public string Result => result;
    public string Kind => kind;
    public override string ToString() => string.Join(", ", new[] { Speed, When, Slots, Result }.Where(s => s.Length > 0));
}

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
        LookForRoom();
        if (!_loaded) _ = LoadAsync();
    }

    public override bool TicksHidden => true;
    public override void OnTick()
    {
        if (_memTest is null) { LookForRoom(); return; }
        var s = _memTest.Status();
        MemProgress = s.Progress * 100;
        Raise(nameof(MemProgress));
        // The first few seconds say nothing about the rest.
        string left = s.Progress > 0.03 && s.Elapsed.TotalSeconds > 10 ? Loc.F("mem.left", Math.Max(1, (int)Math.Round(s.Elapsed.TotalMinutes * (1 - s.Progress) / s.Progress))) : Loc.T("mem.left.unknown");
        MemStatus = (s.Errors > 0 ? Loc.F("mem.running.errors", s.Errors.ToString("N0", Culture)) : Loc.T("mem.running")) + " " + left;
        RunDetail = Loc.F("oc.mem.running", s.Pass, MemPasses, Loc.T("oc.mem.test." + s.Test), ValueFormatter.Bytes(s.TestedBytes, Culture), s.Errors, s.Elapsed.ToString(@"h\:mm\:ss")) + (s.ReleasedBytes > 0 ? " " + Loc.F("mem.released", ValueFormatter.Bytes(s.ReleasedBytes, Culture)) : "");
    }

    private string _runDetail = "";
    public string RunDetail { get => _runDetail; private set => Set(ref _runDetail, value); }
    public bool MemIdle => !MemRunning;

    // ---- answer ----
    private sealed record Saved(long errors, long bytesTested, double minutes = 0, long memory = 0, long locked = -1, bool interrupted = false, int pass = 0, int passes = 0, long released = 0, long total = 0, int speed = 0, string[]? slots = null, long installed = 0, string[]? parts = null)
    {
        /// <summary>"user" or "failed": not to the end. Never stored; it stands in the card so that an older "passed" does not.</summary>
        [System.Text.Json.Serialization.JsonIgnore] public string Unfinished { get; init; } = "";
    }
    private (DateTime At, Saved Run)? _unfinished;

    // ---- how much of the memory ----
    /// <summary>Below this "no errors" says little: the bad place may lie in the part that was in use.</summary>
    internal static bool Partly(long tested, long total) => total > 0 && tested > 0 && tested < total * 0.6;
    internal static string Covered(long tested, long total) => total <= 0 || tested <= 0 ? ""
        : " " + Loc.F(Partly(tested, total) ? "mem.covered.part" : "mem.covered", ValueFormatter.Bytes(tested, Culture), ValueFormatter.Bytes(total, Culture));
    private string _room = "";
    /// <summary>What a test could reach at this moment; it grows while programs are being closed.</summary>
    public string Room { get => _room; private set => Set(ref _room, value); }
    private void LookForRoom()
    {
        var (free, promise) = MemoryTest.FreeNow();
        long total = MemoryTest.Total(), reach = MemoryTest.Target(free, MemoryTest.Most(free, promise), MemShare);
        Room = MemRunning || total <= 0 ? "" : Loc.F("mem.room", ValueFormatter.Bytes(reach, Culture), ValueFormatter.Bytes(total, Culture));
    }
    private (DateTime At, Saved Run)? _last;
    public bool HasAnswer => _last is not null && !MemRunning;
    public string AnswerKind => _last?.Run is not { } r ? "ok" : r.errors > 0 ? "bad" : r.interrupted || r.Unfinished.Length > 0 ? "warn" : "ok";
    public string AnswerBadge => _last is not { } l ? "" : Loc.T(l.Run.errors > 0 ? "mem.badge.bad" : l.Run.Unfinished.Length > 0 ? "mem.badge.unfinished" : l.Run.interrupted ? "mem.badge.cut" : "mem.badge.ok");
    public string AnswerTitle => _last is not { } l ? "" : l.Run.errors > 0 ? Loc.F("mem.answer.bad", l.Run.errors.ToString("N0", Culture)) : l.Run.Unfinished.Length > 0 ? Loc.T("mem.answer.unfinished." + l.Run.Unfinished) : l.Run.interrupted ? Loc.F("mem.answer.cut", l.Run.pass, l.Run.passes) : Loc.T(Partly(l.Run.memory, l.Run.total) ? "mem.answer.ok.part" : "mem.answer.ok");
    public string AnswerText => _last is not { } l ? "" : l.Run.errors > 0 ? Loc.T("mem.answer.bad.text") + (l.Run.interrupted ? " " + Loc.T("mem.answer.bad.cut") : "") : l.Run.Unfinished.Length > 0 ? BiosNote.With(Loc.T(l.Run.Unfinished == "hung" ? "mem.answer.unfinished.hung.text" : "mem.answer.unfinished.text")) : l.Run.interrupted ? Loc.T("mem.answer.cut.text") + BiosNote.Text : l.Run.minutes >= 25 ? Loc.T("mem.answer.ok.long") : Loc.T("mem.answer.ok.short");
    /// <summary>When and how much, in small letters: nobody has to read it to know what to do.</summary>
    public string AnswerDetail => _last is not { } l ? "" : Loc.F("mem.when", l.At.ToLocalTime().ToString("g", Culture), ValueFormatter.Bytes(l.Run.bytesTested, Culture))
        + (l.Run.errors > 0 ? "" : Covered(l.Run.memory, l.Run.total))
        + (l.Run.minutes >= 1 ? " " + Loc.F("mem.minutes", l.Run.minutes.ToString("0", Culture)) : "")
        // What Windows may have moved to the drive was not necessarily tested as memory.
        + (l.Run.locked >= 0 && l.Run.memory > 0 && l.Run.locked < l.Run.memory * 0.9 ? " " + Loc.F("mem.notLocked", ValueFormatter.Bytes(l.Run.memory - l.Run.locked, Culture)) : "")
        + (l.Run.released > 0 ? " " + Loc.F("mem.released", ValueFormatter.Bytes(l.Run.released, Culture)) : "");
    public IReadOnlyList<string> Steps => _last?.Run.errors > 0 ? [.. MemoryTrials.Steps(_installed.Count, Modules.Any(m => m.Above)).Select((key, i) => $"{i + 1}. {Loc.T(key)}" + (i == 0 ? BiosNote.Text : ""))] : [];

    // ---- what several tests say together ----
    private List<MemoryModule> _installed = [];
    private List<MemoryTrial> _trials = [];
    /// <summary>Errors before, none now: what has changed in between is the cause.</summary>
    public string Conclusion => MemoryTrials.Conclude(_trials) is ({ Length: > 0 } key, { } bad)
        ? Loc.F("mem.conclude." + key, bad.Speed, _trials.MaxBy(t => t.Utc)!.Speed, bad.Slots.Count, _trials.MaxBy(t => t.Utc)!.Slots.Count) : "";
    /// <summary>The last ones, to keep track while testing one module after the other.</summary>
    public IReadOnlyList<TrialRow> Trials => Listed.Count() < 2 ? [] : [.. Listed.OrderByDescending(t => t.Utc).Take(6).Select(TrialText)];
    /// <summary>A test that was cut off has no speed: after the PC went down nobody knows it any more.</summary>
    private IEnumerable<MemoryTrial> Listed => _trials.Where(t => t.Speed > 0 || t.Cut);
    public bool HasTrials => Trials.Count > 0;
    private TrialRow TrialText(MemoryTrial t) => new(t.Utc.ToLocalTime().ToString("g", Culture), SpeedText(t.Speed),
        // The slots only say something when modules were taken out or moved between the tests.
        _trials.Where(x => x.Speed > 0 && x.Slots.Count > 0).Select(x => string.Join(", ", x.Slots)).Distinct().Count() > 1 ? string.Join(", ", t.Slots) : "",
        // A test the PC did not survive found no errors either, and is the opposite of a good one.
        t.Errors > 0 ? Loc.F("mem.trial.errors", t.Errors.ToString("N0", Culture)) : Loc.T(t.Cut ? "mem.badge.cut" : "mem.badge.ok"), t.Errors > 0 ? "bad" : t.Cut ? "warn" : "ok");
    /// <param name="json">A stored test. Memory that was given back on the way counts as asked for, or half of the work would look like all of it.</param>
    internal static MemoryTrial? TrialOf(DateTime at, string json) => System.Text.Json.JsonSerializer.Deserialize<Saved>(json) is not { } s ? null
        : new(at, s.errors, s.memory + s.released is > 0 and var asked ? (double)s.bytesTested / asked : 0, s.speed, s.slots ?? [], s.installed, s.interrupted, s.installed > 0 ? (double)s.memory / s.installed : 0)
            { Parts = s.parts is { } p && p.All(x => x.Length > 0) ? p : [] };
    public bool HasErrors => MemErrors.Count > 0;

    private void LoadLast()
    {
        try
        {
            var runs = Services.Database.ListRuns(MemoryRunKind).OrderByDescending(r => r.StartedUtc).Take(30).ToList();
            _last = runs is [var run, ..] && System.Text.Json.JsonSerializer.Deserialize<Saved>(run.Json) is { } s ? (run.StartedUtc, s) : null;
            if (_unfinished is { } broken && !(_last?.At > broken.At)) _last = broken;
            _trials = [];
            foreach (var r in runs)
                try { if (TrialOf(r.StartedUtc, r.Json) is { } old) _trials.Add(old); }
                catch (System.Text.Json.JsonException) { /* a damaged old result says nothing */ }
        }
        catch (Exception ex) { _last = null; Main.NoticeDamage(ex); }
        RaiseAnswer();
    }
    private void RaiseAnswer() { foreach (string p in new[] { nameof(MemIdle), nameof(HasAnswer), nameof(AnswerKind), nameof(AnswerBadge), nameof(AnswerTitle), nameof(AnswerText), nameof(AnswerDetail), nameof(Steps), nameof(HasErrors), nameof(Conclusion), nameof(Trials), nameof(HasTrials) }) Raise(p); }

    /// <summary>A made-up test that was stopped, for design checks.</summary>
    public void ShowStopped(bool hung = false) { _last = (DateTime.UtcNow, new(0, 61L << 30, 4) { Unfinished = hung ? "hung" : "user" }); _trials = []; RaiseAnswer(); }
    /// <summary>A made-up failure for design checks.</summary>
    public void ShowInterrupted() { _last = (DateTime.UtcNow, new(0, 61L << 30, 24, interrupted: true, pass: 3, passes: 10)); _trials = [new(DateTime.UtcNow.AddHours(-3), 14, 32, 3600, ["DIMM_A2", "DIMM_B2"], 32L << 30), new(DateTime.UtcNow, 0, 9, 0, [], 0, Cut: true)]; RaiseAnswer(); }
    /// <param name="cured">The same modules, slower and without errors.</param>
    public void ShowExample(bool cured = false)
    {
        var now = DateTime.UtcNow;
        string[] both = ["DIMM_A2", "DIMM_B2"];
        // The same modules as in the result; those of this PC next to a made-up failure would look like their fault.
        ShowModules([.. both.Select(slot => new MemoryModule(slot, "Example", "DDR4-3600", 16L << 30, cured ? 2666 : 3600, 3600, "", 4))]);
        _trials = [new(now.AddHours(-3), 14, 32, 3600, both, 32L << 30)];
        if (cured) _trials.Add(new(now, 0, 32, 2666, both, 32L << 30));
        _last = cured ? (now, new(0, 800L << 30, 48, memory: 25L << 30, total: 32L << 30)) : (now, new(14, 61L << 30, 42));
        if (!cured) MemErrors.Add("0x1A2B3C40  4711 → 4731  bit 5");
        RaiseAnswer();
    }

    /// <summary>0 = the board does not tell, which is common in virtual machines; that is no speed.</summary>
    internal static string SpeedText(int mts) => mts > 0 ? Loc.Said($"{mts} MT/s") : Loc.T("common.unknown");

    private async Task LoadAsync()
    {
        _loaded = true;
        LoadLast();
        var modules = _installed = await Task.Run(() => { _ = Volt.Windows.Inventory.ExtendedInventory.IsLaptop(); return MemoryModules.Read(); }); // asks Windows the first time
        ShowModules(modules);
        RaiseAnswer();
    }

    private void ShowModules(IReadOnlyList<MemoryModule> modules)
    {
        Modules.Clear();
        bool laptop = Volt.Windows.Inventory.ExtendedInventory.IsLaptop();
        foreach (var m in modules)
        {
            bool limited = m.BelowRating && (laptop || MemoryModules.Plain(m.PartNumber)); // the same rule as in "All checks"
            string note = m.RatedMts is null ? Loc.T("oc.mem.unknownRating")
                : m.AboveRating ? Loc.F("oc.mem.above", m.RatedMts)
                : limited ? Loc.F("oc.mem.limited", m.RatedMts)
                : m.BelowRating ? Loc.F("oc.mem.below", m.RatedMts)
                : Loc.F("oc.mem.atRating", m.RatedMts);
            Modules.Add(new ModuleRow(m.Slot, $"{string.Join(" ", new[] { m.Manufacturer, m.PartNumber }.Where(s => s.Length > 0).DefaultIfEmpty("–"))} · {ValueFormatter.Bytes(m.CapacityBytes, Culture)}" + (m.DdrGeneration > 0 ? $" DDR{m.DdrGeneration}" : ""),
                SpeedText(m.ConfiguredMts), note, m.AboveRating || m.BelowRating && !limited, m.AboveRating));
        }
        ModulesUnread = Modules.Count == 0;
        Raise(nameof(ModulesUnread));
    }
    public bool ModulesUnread { get; private set; }

    public override void OnLanguageChanged()
    {
        if (_loaded) _ = LoadAsync();
        base.OnLanguageChanged();
    }

    /// <summary>A test must not outlive the window: it holds most of the memory.</summary>
    public void Shutdown()
    {
        _noteTimer?.Dispose();
        if (_memTest is null) return;
        _memTest.Dispose();
        _note.Clear(); // closed on purpose
    }

    // ---- when the PC goes down in the middle ----
    private MemoryNote? _noteFile;
    private MemoryNote _note => _noteFile ??= new(Services.DataDirectory);
    private System.Threading.Timer? _noteTimer;
    private long _notedErrors;
    private int _noteTurn;

    private void StartNotes()
    {
        (_notedErrors, _noteTurn) = (0, 0);
        _noteTimer?.Dispose();
        // A new error at once, everything else every ten seconds.
        _noteTimer = new(_ =>
        {
            if (_memTest is not { } test) return;
            var s = test.Status();
            if (!s.Running || s.Errors == _notedErrors && _noteTurn++ % 10 != 0) return;
            _notedErrors = s.Errors;
            _note.Write(_memStartedUtc, s, MemPasses, test.AllocatedBytes);
        }, null, TimeSpan.Zero, TimeSpan.FromSeconds(1));
    }

    /// <summary>At the start of Volt: files a test that the PC did not survive. Returns what to tell the user.</summary>
    /// <param name="end">How the run of Volt before ended.</param>
    public string? TakeOver(RunEnd? end)
    {
        if (Services.Database.InMemory) return null; // it could not be filed; the next start will do it
        if (_note.Take(RunEnd.PcWentDown(end) ? DateTime.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64) : DateTime.MinValue, keep: true) is not { } cut) return null;
        var e = cut.Entry;
        string text = e.Errors > 0 ? Loc.F("mem.answer.bad", e.Errors.ToString("N0", Culture)) : Loc.F("mem.answer.cut", e.Pass, e.Passes);
        try { Services.Database.SaveRunDurable(MemoryRunKind, e.StartedUtc, text, System.Text.Json.JsonSerializer.Serialize(new { format = "volt-memtest", schema = 1, errors = e.Errors, bytesTested = e.Tested, minutes = e.Minutes, memory = e.Memory, interrupted = cut.PcWentDown, pass = e.Pass, passes = e.Passes, total = MemoryTest.Total() })); }
        catch (Exception) { /* history is optional */ }
        _note.Clear(); // only now: the PC may go down again at any moment
        return BiosNote.With(text + ". " + Loc.T(e.Errors > 0 ? "mem.answer.bad.text" : "mem.answer.cut.text"));
    }

    public const string MemoryRunKind = "memtest";
    private DateTime _memStartedUtc;

    private void StartMemTest()
    {
        if (Volt.Core.Sampling.LostWorkers.Any) { MemStatus = Loc.T("test.held"); return; }
        if (!Confirm.Ask(Loc.T("oc.mem.confirm"))) return;
        MemErrors.Clear();
        _unfinished = null;
        try
        {
            var (free, promise) = MemoryTest.FreeNow();
            long most = MemoryTest.Most(free, promise);
            if (most < 256L << 20) { MemStatus = Loc.T("mem.noRoom"); return; }
            _memTest = new MemoryTest(new MemoryTestOptions { Passes = MemPasses, Share = MemShare });
            _memTest.Stopped += reason => Ui(() => OnMemStopped(reason));
            _memStartedUtc = DateTime.UtcNow;
            _memTest.Start(free, most);
            Room = "";
            StartNotes();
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
        _noteTimer?.Dispose();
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
                Services.Database.SaveRun(MemoryRunKind, _memStartedUtc, MemStatus, System.Text.Json.JsonSerializer.Serialize(new { format = "volt-memtest", schema = 1, errors = s.Errors, bytesTested = s.TestedBytes, minutes = s.Elapsed.TotalMinutes, memory = _memTest.AllocatedBytes, locked = s.LockedBytes, released = s.ReleasedBytes, total = MemoryTest.Total(),
                    speed = _installed.Select(m => m.ConfiguredMts).DefaultIfEmpty(0).Min(), slots = _installed.Select(m => m.Slot).ToArray(), parts = _installed.Select(m => m.PartNumber).ToArray(), installed = _installed.Sum(m => m.CapacityBytes) }));
            }
            catch (Exception) { /* history is optional */ }
        _memTest.Dispose();
        _memTest = null;
        _note.Clear();
        MemProgress = 0;
        RunDetail = "";
        // The card says it, also that there is no result: an older one would look like that of this test.
        if (s.Errors == 0 && reason != "done") _unfinished = (_memStartedUtc, new(0, s.TestedBytes, s.Elapsed.TotalMinutes) { Unfinished = reason is "user" or "hung" ? reason : "failed" });
        MemStatus = "";
        LoadLast();
        Raise(nameof(MemProgress));
        Raise(nameof(MemRunning));
        RaiseAnswer();
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    private static IEnumerable<int> BitsOf(ulong v) => Enumerable.Range(0, 64).Where(b => (v >> b & 1) != 0);
}
