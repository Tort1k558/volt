using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using Volt.Desktop.Infrastructure;
using Volt.Windows.Crashes;
using Volt.Windows.Inventory;
using Volt.Windows.Optimization;

namespace Volt.Desktop.ViewModels;

/// <summary>With BitLocker Windows may ask for the recovery key after changes in the BIOS. Whoever does not have it then loses everything on the drive.</summary>
internal static class BiosNote
{
    public static string Text => DriveEncryption.AsksForKey ? " " + Loc.T("bios.bitlocker") : "";
    /// <summary>Every step that sends people into the BIOS or renews it.</summary>
    /// <summary>A text with the note behind it, if it leads into the BIOS.</summary>
    public static string With(string text) => text.Contains("BIOS", StringComparison.Ordinal) ? text + Text : text;
    internal static readonly HashSet<string> Steps = ["mem.rated", "mem.defaults", "cpu.defaults", "disk.mode", "pcie.speed", "pcie.driver", "stop.defaults", "stop.drivers"];
}

/// <summary>One step of the plan with the user's mark and, for changes, what happened to the crashes since.</summary>
public sealed class CrashStepRow(int number, CrashStep step, DateTime? doneUtc, StepOutcome? outcome, CrashesViewModel owner) : ObservableObject
{
    public int Number => number;
    public CrashStep Step => step;
    public string Title => Loc.T($"inv.step.{step.Id}");
    public string Why => Loc.T($"inv.step.{step.Id}.why") + (BiosNote.Steps.Contains(step.Id) ? BiosNote.Text : "");
    public bool Done
    {
        get => doneUtc is not null;
        set => owner.Mark(step, value);
    }
    public string DoneText => doneUtc is { } d ? Loc.F("inv.doneAt", d.ToLocalTime().ToString("d", Loc.Instance.Localizer.Culture)) : "";
    public string OutcomeText => outcome is null ? "" : outcome.Kind switch
    {
        "failed" => Loc.F("inv.out.failed", outcome.NewCrashes),
        "helped" => Loc.F("inv.out.helped", outcome.QuietDays),
        _ => Loc.F("inv.out.waiting", outcome.QuietDays, outcome.NeededDays),
    };
    public string OutcomeKind => outcome?.Kind switch { "failed" => "bad", "helped" => "ok", _ => "info" };
    public bool HasPage => step.Page.Length > 0;
    public string PageText => HasPage ? Loc.T(step.Page) : "";
}

/// <param name="Hint">Codes and addresses for those who look them up, shown when the mouse rests on the line; null when there are none.</param>
public sealed record CrashEvidenceLine(string Text, string? Hint) : SpokenRecord
{
    public static CrashEvidenceLine Of(CrashEvidence e, CultureInfo culture)
    {
        var args = e.Args.Select(a => a is DateTime d ? d.ToLocalTime().ToString("d", culture) : a).ToArray();
        string key = "inv.ev." + e.Key;
        if (e.Key == "named" && args[0] is string driver) args[0] = CrashRow.Named(driver);
        return new(Loc.F(key, args), Loc.Instance.Localizer.Has(key + ".hint") ? Loc.F(key + ".hint", args) : null);
    }
}

public sealed record CrashSuspectCard(CrashSuspect Suspect, bool Main, IReadOnlyList<CrashEvidenceLine> Evidence, IReadOnlyList<CrashStepRow> Steps) : SpokenRecord
{
    public string Title => Loc.T($"inv.suspect.{Suspect.Id}");
    /// <summary>For these the log knows no culprit, and none is claimed.</summary>
    private bool Open => CrashAnswer.Open(Suspect);
    public string Label => Loc.T(Open ? "inv.open" : Main && Suspect.Weak ? "inv.first" : Main ? "inv.main" : "inv.also");
    public string Kind => Main && !Open && !Suspect.Weak ? "bad" : "warn";
    public string Glyph => Suspect.Id switch
    {
        "memory" => "\uE964", "driver" => "\uE90F", "storage" => "\uEDA2", "gpu" or "monitor" => "\uE7F4", "cpu" => "\uE950", _ => "\uE945",
    };
}

/// <summary>Blue screen investigation: suspects with evidence, an ordered plan and whether a change helped.</summary>
public sealed partial class CrashesViewModel
{
    private List<CrashInfo> _crashes = [];
    private CrashFacts _facts = new();
    private RelayCommand? _openStep;

    public ObservableCollection<CrashSuspectCard> Suspects { get; } = [];
    public bool HasSuspects => Suspects.Count > 0;
    public string QuietText { get; private set; } = "";
    /// <summary>Broken device entries without a loaded driver look alarming but cannot crash Windows.</summary>
    public string InnocentText { get; private set; } = "";
    public RelayCommand OpenStepCommand => _openStep ??= new RelayCommand(p =>
    {
        if (p is CrashStepRow { HasPage: true } row && Main.FindPage(row.Step.Page) is { } page) Main.Navigate(page);
    });

    // ---- the answer, and what its buttons lead to ----
    private CrashCase _case = new();
    private bool _made, _planOpen, _programsOpen;
    /// <summary>What it was, how sure that is, what to do next, and whether the PC may be used.</summary>
    public PlayResult? Result { get; private set; }
    public bool Reading => Result is null;
    public bool PlanOpen { get => _planOpen; set => Set(ref _planOpen, value); }
    public bool ProgramsOpen { get => _programsOpen; set => Set(ref _programsOpen, value); }
    public string SuspectSummary => Suspects.Count == 0 ? "" : Suspects[0].Title + (Suspects.Count > 1 ? " +" + (Suspects.Count - 1) : "");
    /// <summary>The list that was asked for stands below the edge.</summary>
    internal Action<string>? Wanted { get; set; }

    private void Go(string target)
    {
        switch (target)
        {
            case "plan": PlanOpen = true; Wanted?.Invoke(target); return;
            case "programs": ProgramsOpen = true; Wanted?.Invoke(target); return;
            case "admin": RestartAdminCommand.Execute(null); return;
            case "pagefile": OpenPageFileCommand.Execute(null); return;
            case "apps": try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:appsfeatures") { UseShellExecute = true }); } catch (Exception) { /* the page is missing in this Windows */ } return;
            default: if (Main.FindPage(target) is { } page) Main.Navigate(page); return;
        }
    }

    private IReadOnlyList<SuddenStop> _stops = [];
    private List<Volt.Core.Analysis.LastMoments> _moments = [];
    private int _cutTests;
    /// <summary>Blue screens first, then what went off or froze without one. All of them: the one of the last crash may be the weakest.</summary>
    internal static List<CrashSuspect> Everything(IReadOnlyList<CrashInfo> crashes, CrashFacts facts, IReadOnlyList<SuddenStop> stops, IReadOnlyList<Volt.Core.Analysis.LastMoments> moments, int cutTests, DateTime nowUtc) =>
        [.. CrashInvestigator.Build(crashes, facts), .. StopPlan.Build(stops, moments, cutTests, nowUtc)];

    /// <summary>
    /// As the page and the report show them: the suspect of the last crash first, then the strongest others. Main is false when nothing
    /// known belongs to the last crash; then nobody is called the main suspect.
    /// </summary>
    internal static (List<CrashSuspect> All, bool Main) Ordered(CrashCase c)
    {
        var all = Everything(c.Crashes, c.Facts, c.Stops, c.Moments, c.CutTests, c.Now);
        var end = CrashAnswer.LastEnd(c, all);
        var focus = CrashAnswer.Focus(c, end, all);
        var others = all.Where(s => s != focus).ToList();
        List<CrashSuspect> shown = [.. others.Where(s => !CrashAnswer.OfStops.Contains(s.Id)).Take(3), .. others.Where(s => CrashAnswer.OfStops.Contains(s.Id)).Take(2)];
        return (focus is null ? shown : [focus, .. shown], focus is not null || end is null);
    }

    private (CrashFacts Facts, int CutTests) ReadFacts(StopHistory history)
    {
        IEnumerable<TestRun> Runs(string kind) => Services.Database.ListRuns(kind).Select(r => new TestRun(r.StartedUtc, r.Json));
        DateTime? Changed(string prefix) => Services.Settings.CrashSteps.Where(s => s.Key.StartsWith(prefix, StringComparison.Ordinal) && s.Key != "mem.test" && s.Key != "cpu.test" && s.Key != "gpu.test" && s.Key != "stop.record" && s.Key != "stop.load").Select(s => (DateTime?)s.Value).Max();
        var changed = new[] { Changed("mem."), Changed("cpu."), Changed("stop.") }.Max();
        var tests = TestHistory.Read(Runs(StressViewModel.RunKind), Runs(MemoryViewModel.MemoryRunKind), changed);
        long gpuErrors = 0;
        foreach (var run in Runs(GpuStressPanel.RunKind).Where(r => Changed("gpu.") is not { } at || r.StartedUtc >= at))
            try
            {
                using var json = JsonDocument.Parse(run.Json);
                foreach (string name in new[] { "ComputeErrors", "VramErrors" })
                    if (json.RootElement.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.Number) gpuErrors += e.GetInt64();
            }
            catch (JsonException) { }
        var since = DateTime.UtcNow.AddDays(-StopPlan.Days);
        return (new CrashFacts
        {
            GraphicsHangs = [.. history.Hangs.Where(t => t > since)], HangStops = history.Stops.Count(s => s.Clue == "gpu" && s.TimeUtc > since),
            Memory = MemoryModules.Read(), ToolDrivers = CrashInvestigator.RunningToolDrivers(), HibernationEnabled = HibernationTweak.Enabled(),
            Dumps = CrashInvestigator.DumpCount(), TestErrors = tests.MemoryErrors, CpuTestErrors = tests.CpuErrors, LastTestUtc = tests.LastPassUtc, GpuTestErrors = gpuErrors, SystemDriveErrors = DiskErrors.OfSystemDrive(), Behind = PciDevices.Behind,
        }, tests.CutUtc.Count(t => t > since));
    }

    /// <summary>Suspects with evidence for the report, without the page.</summary>
    internal List<CrashSuspectCard> Investigate(List<CrashInfo> crashes)
    {
        var culture = Loc.Instance.Localizer.Culture;
        var history = StopHistory.Read();
        if (crashes.Count + history.Stops.Count + history.Hangs.Count == 0) return [];
        var (facts, cut) = ReadFacts(history);
        var (all, main) = Ordered(new() { Crashes = crashes, Facts = facts, Stops = history.Stops, CutTests = cut });
        return all.Select((s, i) => new CrashSuspectCard(s, main && i == 0, s.Evidence.Select(e => CrashEvidenceLine.Of(e, culture)).ToList(), [])).ToList();
    }

    private string ReadInnocent()
    {
        try
        {
            // Codes for devices whose driver is missing, damaged in the registry or disabled: nothing is running for them.
            var idle = DriverInventory.Read().Where(d => d.ProblemCode is 1 or 18 or 19 or 28 or 32 or 39 or 45).Select(d => d.Device).Distinct().Take(3).ToList();
            return idle.Count == 0 ? "" : Loc.F("inv.innocent", string.Join(", ", idle));
        }
        catch (Exception) { return ""; }
    }

    private void BuildPlan()
    {
        var culture = Loc.Instance.Localizer.Culture;
        var made = _case with { Marks = _made ? _case.Marks : Services.Settings.CrashSteps, Now = _made ? _case.Now : DateTime.UtcNow };
        var (now, marks) = (made.Now, made.Marks);
        // The suspect of the last crash stands first, as in the answer above.
        var (all, main) = Ordered(made);
        Suspects.Clear();
        int number = 1;
        var used = new HashSet<string>();
        foreach (var suspect in all)
        {
            var steps = new List<CrashStepRow>();
            foreach (var step in suspect.Steps.Where(s => used.Add(s.Id)))
            {
                DateTime? done = marks.TryGetValue(step.Id, out var at) ? at : null;
                var outcome = step.Change && done is { } changed ? CrashInvestigator.Judge(suspect.TimesUtc ?? _crashes.Select(c => c.TimeUtc), changed, now, made.RanSince) : null;
                steps.Add(new CrashStepRow(number++, step, done, outcome, this));
            }
            var evidence = suspect.Evidence.Select(e => CrashEvidenceLine.Of(e, culture)).ToList();
            Suspects.Add(new CrashSuspectCard(suspect, main && Suspects.Count == 0, evidence, steps));
        }
        QuietText = _crashes.Count == 0 ? "" : Loc.F("inv.quiet", Math.Max(0, (int)(now - _crashes.Max(c => c.TimeUtc)).TotalDays));
        Result = new(CrashAnswer.Of(made, Services.Elevated && !_made, Go, step => Mark(step, true)));
        foreach (string p in new[] { nameof(HasSuspects), nameof(QuietText), nameof(InnocentText), nameof(SuspectSummary), nameof(Result), nameof(Reading) }) Raise(p);
    }

    public void Mark(CrashStep step, bool done)
    {
        if (done) Services.Settings.CrashSteps[step.Id] = DateTime.UtcNow;
        else Services.Settings.CrashSteps.Remove(step.Id);
        Services.Settings.Save();
        Ui(BuildPlan);
    }
}
