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
    private CancellationTokenSource? _run;
    private string _status = "";
    private double _percent;
    private bool _checking, _final;

    public UpdateViewModel(MainViewModel main)
    {
        _main = main;
        CheckCommand = new RelayCommand(() => _ = CheckAsync(quiet: false), () => !_checking && !Installing);
        InstallCommand = new RelayCommand(() => _ = InstallAsync(), () => Available && !Installing);
        CancelCommand = new RelayCommand(() => _run?.Cancel(), () => Installing && !_final);
        PageCommand = new RelayCommand(() => { if (_release is { } r) Open(r.Url); });
        RevertCommand = new RelayCommand(Revert, () => CanRevert && !Installing);
        AnswerCommand = new RelayCommand(p => { Auto = p as string == "yes"; if (Auto) _ = CheckAsync(quiet: true); });
    }

    public RelayCommand CheckCommand { get; }
    public RelayCommand InstallCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand PageCommand { get; }
    public RelayCommand RevertCommand { get; }
    public RelayCommand AnswerCommand { get; }

    private AppSettings S => _main.Services.Settings;
    public bool Available => _release is not null;
    public string Title => _release is { } r ? Loc.F("update.title", r.Tag.TrimStart('v')) : "";
    public string Notes => _release?.Notes is { Length: > 0 } text ? ShortNotes(text, Loc.Instance.Language) : "";

    /// <summary>The first points of the release notes without Markdown marks, in Russian when the notes have a Russian part.</summary>
    public static string ShortNotes(string text, string language)
    {
        const string russian = "### По-русски";
        text = text.Replace("\r", "");
        int at = text.IndexOf(russian, StringComparison.Ordinal);
        string part = at < 0 ? text : language == "ru" ? text[(at + russian.Length)..] : text[..at];
        return string.Join("\n", part.Split('\n').Where(l => l.StartsWith("- ", StringComparison.Ordinal)).Take(6)
            .Select(l => "•  " + l[2..].Replace("**", "").Replace("`", "")).Select(l => l.Length > 170 ? l[..169] + "…" : l));
    }
    public bool Installing => _run is not null;
    public double Percent { get => _percent; private set => Set(ref _percent, value); }
    public string Status { get => _status; private set { if (Set(ref _status, value)) { Raise(nameof(HasStatus)); Raise(nameof(ShowPlainStatus)); } } }
    public bool HasStatus => Status.Length > 0;
    /// <summary>Answers such as "you have the latest version", when there is no card to put them on.</summary>
    public bool ShowPlainStatus => HasStatus && !Available;
    public bool CanRevert { get { try { return UpdateFiles.CanRollBack(Updater.AppFolder); } catch (Exception) { return false; } } }

    /// <summary>Looking for updates by itself is a connection to the internet, so the user decides; asked once.</summary>
    public bool Ask => S.CheckUpdates is null && !Available;
    public bool Auto
    {
        get => S.CheckUpdates == true;
        set { S.CheckUpdates = value; S.Save(); Raise(); Raise(nameof(Ask)); }
    }

    private static void Open(string url) => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });

    private void Refresh()
    {
        foreach (string p in new[] { nameof(Available), nameof(ShowPlainStatus), nameof(Title), nameof(Notes), nameof(Installing), nameof(CanRevert), nameof(Ask) }) Raise(p);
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
            var latest = await OnlineService.LatestReleaseAsync(includePrerelease: current.Contains('-'));
            S.LastUpdateCheckUtc = DateTime.UtcNow;
            S.Save();
            bool newer = latest is not null && OnlineService.CompareVersions(latest.Tag, current) > 0;
            _release = newer ? latest : null;
            Status = newer || quiet ? "" : latest is null ? Loc.T("update.none") : Loc.F("update.latest", current);
        }
        catch (Exception ex) { if (!quiet) Status = Loc.F("update.failed", ex.Message); }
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
        if (!Confirm.Ask(Loc.T("update.revert.confirm"))) return;
        try
        {
            // The daily check would offer the same version again at once.
            Auto = false;
            Updater.StartGuard(Updater.AppFolder, revert: true);
            Application.Current!.Shutdown();
        }
        catch (Exception ex) { Status = Loc.F("update.error.replace", ex.Message); Refresh(); }
    }
}
