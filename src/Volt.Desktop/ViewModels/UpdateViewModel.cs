using System.IO;
using System.Windows;
using System.Windows.Input;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.Services;

namespace Volt.Desktop.ViewModels;

/// <summary>Finding and installing a new version; shown on the start page and in Settings.</summary>
public sealed class UpdateViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private OnlineService.ReleaseInfo? _release;
    private List<OnlineService.ReleaseInfo> _missed = [];
    private CancellationTokenSource? _run;
    private string _status = "";
    private double _percent;
    private bool _checking, _final;

    public UpdateViewModel(MainViewModel main)
    {
        _main = main;
        CheckCommand = new RelayCommand(() => _ = CheckAsync(quiet: false), () => !_checking && !Installing);
        InstallCommand = new RelayCommand(() => _ = InstallAsync(), () => Available && !Installing && !ByWinget);
        CopyCommand = new RelayCommand(() => { try { Clipboard.SetText(WingetCommand); } catch (System.Runtime.InteropServices.COMException) { /* another program holds the clipboard; the text can be marked */ } });
        CancelCommand = new RelayCommand(() => _run?.Cancel(), () => Installing && !_final);
        PageCommand = new RelayCommand(() => { if (_release is { } r) Open(r.Url); });
        RevertCommand = new RelayCommand(Revert, () => CanRevert && !Installing);
        AnswerCommand = new RelayCommand(p => { Auto = p as string == "yes"; if (Auto) _ = CheckAsync(quiet: true); });
    }

    public RelayCommand CheckCommand { get; }
    public RelayCommand InstallCommand { get; }
    public RelayCommand CopyCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand PageCommand { get; }
    public RelayCommand RevertCommand { get; }
    public RelayCommand AnswerCommand { get; }

    private AppSettings S => _main.Services.Settings;
    public bool Available => _release is not null;
    public string Title => _release is { } r ? Loc.F("update.title", r.Tag.TrimStart('v')) : "";
    public string Notes => Summary(_missed.Select(r => r.Notes ?? "").ToList(), Loc.Instance.Language);

    public const int MostLines = 6;

    /// <summary>
    /// What somebody missed who comes from an older version. One release: its points. Several: the first point of each, newest
    /// first, and how many more there are.
    /// </summary>
    public static string Summary(IReadOnlyList<string> notes, string language)
    {
        if (notes.Count <= 1) return notes.Count == 0 ? "" : ShortNotes(notes[0], language);
        var leads = notes.Select(n => ShortNotes(n, language, 1)).Where(s => s.Length > 0).ToList();
        string text = string.Join("\n", leads.Take(MostLines));
        return leads.Count > MostLines ? text + "\n" + Loc.F("update.more", leads.Count - MostLines) : text;
    }

    /// <summary>The first points of the release notes without Markdown marks, in Russian when the notes have a Russian part.</summary>
    public static string ShortNotes(string text, string language, int most = MostLines)
    {
        const string russian = "### По-русски";
        text = text.Replace("\r", "");
        int at = text.IndexOf(russian, StringComparison.Ordinal);
        string part = at < 0 ? text : language == "ru" ? text[(at + russian.Length)..] : text[..at];
        // How it was tested is for those who read the whole notes.
        int tested = part.IndexOf("### Tested", StringComparison.Ordinal);
        if (tested >= 0) part = part[..tested];
        return string.Join("\n", part.Split('\n').Where(l => l.StartsWith("- ", StringComparison.Ordinal)).Take(most)
            .Select(l => "•  " + l[2..].Replace("**", "").Replace("`", "")).Select(l => l.Length > 170 ? l[..169] + "…" : l));
    }
    /// <summary>winget has installed this copy and has to update it, see <see cref="WingetCopy"/>.</summary>
    public bool ByWinget => WingetCopy.Running;
    public string WingetCommand => WingetCopy.Command;
    public bool CanInstall => !Installing && !ByWinget;
    public bool Installing => _run is not null;
    public double Percent { get => _percent; private set => Set(ref _percent, value); }
    public string Status { get => _status; private set { if (Set(ref _status, value)) { Raise(nameof(HasStatus)); Raise(nameof(ShowPlainStatus)); } } }
    public bool HasStatus => Status.Length > 0;
    /// <summary>Answers such as "you have the latest version", when there is no card to put them on.</summary>
    public bool ShowPlainStatus => HasStatus && !Available;
    public bool CanRevert { get { try { return UpdateFiles.CanRollBack(Updater.AppFolder); } catch (Exception) { return false; } } }

    /// <summary>Looking for updates by itself is a connection to the internet, so the user decides; asked once.</summary>
    public bool Ask => S.CheckUpdates is null && !Available && !_main.Overview.AskAdmin && Services.AppSettings.KnowsVolt(S.FirstUsedUtc, DateTime.UtcNow); // one question at a time
    public bool Auto
    {
        get => S.CheckUpdates == true;
        set { S.CheckUpdates = value; S.Save(); Raise(); Raise(nameof(Ask)); }
    }

    internal void RaiseAsk() => Raise(nameof(Ask));

    private static void Open(string url) => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });

    private void Refresh()
    {
        foreach (string p in new[] { nameof(Available), nameof(ShowPlainStatus), nameof(Title), nameof(Notes), nameof(Installing), nameof(CanInstall), nameof(CanRevert), nameof(Ask) }) Raise(p);
        CommandManager.InvalidateRequerySuggested();
    }
    public void OnLanguageChanged() { Status = ""; RaiseAll(); }

    /// <summary>Once a day, when the user agreed.</summary>
    public Task CheckDailyAsync() => Auto && DateTime.UtcNow - S.LastUpdateCheckUtc > TimeSpan.FromHours(20) ? CheckAsync(quiet: true) : Task.CompletedTask;

    internal async Task CheckAsync(bool quiet)
    {
        if (_checking) return;
        _checking = true;
        if (!quiet) Status = Loc.T("update.checking");
        try
        {
            string current = AppServices.AppVersion.Split('+')[0];
            var newer = await OnlineService.NewerReleasesAsync(current);
            S.LastUpdateCheckUtc = DateTime.UtcNow;
            S.Save();
            _missed = newer ?? [];
            _release = _missed.FirstOrDefault();
            Status = _release is not null || quiet ? "" : newer is null ? Loc.T("update.none") : Loc.F("update.latest", current);
        }
        catch (Exception ex) { if (!quiet) Status = Loc.F("update.failed", ErrorText.Of(ex)); }
        finally
        {
            _checking = false;
            Refresh();
        }
    }

    /// <summary>What must not be interrupted by a restart; null when nothing is going on.</summary>
    private string? Occupied => _main.IsRecording ? "update.busy.recording" : _main.Stress.AnyRunning || _main.Overclock.Tune.Running || _main.Memory.MemRunning || _main.DiskSpeed.Running || _main.Recovery.Running || _main.DriverDelay.Running ? "update.busy.test" : null;

    internal async Task InstallAsync()
    {
        if (_release is not { } release || Installing) return;
        if (Occupied is { } reason) { Status = Loc.T(reason); return; }
        using var source = new CancellationTokenSource();
        _run = source;
        _final = false;
        Percent = 0;
        Refresh();
        try
        {
            await Updater.ForGitHub().PrepareAsync(release, (step, percent) => Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                Percent = step == UpdateStep.Download ? percent * 0.8 : step switch { UpdateStep.Verify => 82, UpdateStep.Trial => 88, _ => 97 };
                Status = step == UpdateStep.Download ? Loc.F("update.step.Download", percent.ToString("0", Loc.Instance.Localizer.Culture)) : Loc.T("update.step." + step);
                if (step == UpdateStep.Ready) { _final = true; CommandManager.InvalidateRequerySuggested(); }
            }), source.Token);
            // A game may have started during the download.
            if (Occupied is { } now) { Status = Loc.T(now); return; }
            Updater.StartGuard(Updater.AppFolder, revert: false);
            Application.Current!.Shutdown();
        }
        catch (OperationCanceledException) { Status = Loc.T("update.cancelled"); }
        catch (UpdateException ex) { Status = Loc.F("update.error." + ex.Key, ex.Detail); }
        catch (Exception ex) { Status = Loc.F("update.error.replace", ex.Message); }
        finally
        {
            _run = null;
            Refresh();
        }
    }

    private void Revert()
    {
        if (Occupied is { } reason) { Status = Loc.T(reason); return; }
        if (Confirm.Ask(Loc.T("update.revert.confirm"))) RevertNow();
    }

    /// <summary>The first build that knows schema 9. Later schemas are opened by all builds from 0.107 on.</summary>
    internal const string KnowsSchemaNine = "0.92.0-alpha.1";
    internal static bool NeedsOlderDatabase(string? version) => version is not null && OnlineService.CompareVersions(version, KnowsSchemaNine) < 0;

    internal void RevertNow()
    {
        try
        {
            if (NeedsOlderDatabase(UpdateFiles.PreviousVersion(Updater.AppFolder))) Volt.Storage.VoltDatabase.PrepareForOlderBuild(Path.GetDirectoryName(_main.Services.Database.FilePath)!);
            // The daily check would offer the same version again at once.
            Auto = false;
            Updater.StartGuard(Updater.AppFolder, revert: true);
            Application.Current!.Shutdown();
        }
        catch (Exception ex) { Status = Loc.F("update.error.replace", ex.Message); Refresh(); }
    }
}
