using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using Volt.Core.Diagnostics;
using Volt.Core.Localization;
using Volt.Core.Model;
using Volt.Core.Testing;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.Services;

namespace Volt.Desktop.ViewModels;

public sealed record Choice<T>(T Value, string Label)
{
    public override string ToString() => Label;
}

public sealed class SettingsViewModel : PageViewModel
{
    private string _usage = "";

    public SettingsViewModel(MainViewModel main) : base(main)
    {
        OpenFolderCommand = new RelayCommand(() => Process.Start(new ProcessStartInfo(Services.DataDirectory) { UseShellExecute = true }));
        ChangeFolderCommand = new RelayCommand(ChangeFolder, () => !Main.IsRecording);
        ResetFolderCommand = new RelayCommand(() => { Services.Settings.DataDirectory = ""; Services.Settings.Save(); Main.ShowBanner(Loc.T("settings.restartNeeded")); },
            () => Services.Settings.DataDirectory.Length > 0);
        LoadDemoCommand = new RelayCommand(() => _ = LoadDemoAsync());
        OpenLicensesCommand = new RelayCommand(OpenLicenses);
        ReportProblemCommand = new RelayCommand(() => _ = ReportProblemAsync());
    }

    public RelayCommand OpenFolderCommand { get; }
    public RelayCommand ChangeFolderCommand { get; }
    public RelayCommand ResetFolderCommand { get; }
    public RelayCommand LoadDemoCommand { get; }
    public RelayCommand OpenLicensesCommand { get; }
    public RelayCommand ReportProblemCommand { get; }

    public List<Choice<string>> Languages { get; } = [new("ru", "Русский"), new("en", "English")];
    public List<Choice<ThemeChoice>> Themes => [new(ThemeChoice.System, Loc.T("settings.theme.system")), new(ThemeChoice.Light, Loc.T("settings.theme.light")), new(ThemeChoice.Dark, Loc.T("settings.theme.dark"))];
    public List<Choice<int>> Periods => [new(1000, Loc.F("settings.period.s", 1)), new(2000, Loc.F("settings.period.s", 2)), new(5000, Loc.F("settings.period.s", 5))];

    public Choice<string> Language
    {
        get => Languages.FirstOrDefault(l => l.Value == Loc.Instance.Language) ?? Languages[1];
        set
        {
            if (value is null || value.Value == Loc.Instance.Language) return;
            Services.Settings.Language = value.Value;
            Services.Settings.Save();
            Loc.Instance.SetLanguage(value.Value);
        }
    }

    public Choice<ThemeChoice> Theme
    {
        get => Themes.First(t => t.Value == Services.Settings.Theme);
        set
        {
            if (value is null || value.Value == Services.Settings.Theme) return;
            Services.Settings.Theme = value.Value;
            Services.Settings.Save();
            ThemeService.Apply(value.Value);
            Raise();
        }
    }

    public Choice<int> Period
    {
        get => Periods.FirstOrDefault(p => p.Value == Services.Hub.PeriodMs) ?? Periods[0];
        set
        {
            if (value is null || Main.IsRecording) return;
            Services.Hub.PeriodMs = value.Value;
            Services.Settings.PeriodMs = value.Value;
            Services.Settings.Save();
            Raise();
        }
    }

    public bool CanChangePeriod => !Main.IsRecording;
    public bool MarkerHotkey
    {
        get => Services.Settings.MarkerHotkey;
        set { Services.Settings.MarkerHotkey = value; Services.Settings.Save(); Raise(); HotkeyChanged?.Invoke(value); }
    }
    public event Action<bool>? HotkeyChanged;

    private void Save([System.Runtime.CompilerServices.CallerMemberName] string? name = null) { Services.Settings.Save(); Raise(name); }

    public bool BackgroundRecording
    {
        get => Services.Settings.BackgroundRecording;
        set
        {
            Services.Settings.BackgroundRecording = value;
            Save();
            if (value) _ = Task.Run(Main.Background.Start); else Main.Background.Stop();
        }
    }

    public List<Choice<int>> BackgroundChoices => [new(10, Loc.F("stress.minutes", 10)), new(30, Loc.F("stress.minutes", 30)), new(60, Loc.F("stress.hours", 1)), new(120, Loc.F("stress.hours", 2))];
    public Choice<int> BackgroundMinutes
    {
        get => BackgroundChoices.FirstOrDefault(c => c.Value == Services.Settings.BackgroundMinutes) ?? BackgroundChoices[1];
        set { if (value is null) return; Services.Settings.BackgroundMinutes = value.Value; Save(); }
    }

    public bool AutoRecordGames
    {
        get => Services.Settings.AutoRecordGames;
        set { Services.Settings.AutoRecordGames = value; Save(); Main.ApplyGameWatcher(); }
    }

    public string ExtraGames
    {
        get => string.Join(", ", Services.Settings.ExtraGames);
        set
        {
            Services.Settings.ExtraGames = Names(value);
            Services.Settings.NotGames = Services.Settings.NotGames.Except(Services.Settings.ExtraGames, StringComparer.OrdinalIgnoreCase).ToList();
            Save();
            RaiseGames();
        }
    }

    public string NotGames
    {
        get => string.Join(", ", Services.Settings.NotGames);
        set
        {
            Services.Settings.NotGames = Names(value);
            Services.Settings.ExtraGames = Services.Settings.ExtraGames.Except(Services.Settings.NotGames, StringComparer.OrdinalIgnoreCase).ToList();
            Save();
            RaiseGames();
        }
    }

    private static List<string> Names(string? value) => (value ?? "").Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(n => n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? n[..^4] : n).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    internal void RaiseGames() { foreach (string p in new[] { nameof(ExtraGames), nameof(NotGames), nameof(HasExtraGames), nameof(HasNotGames) }) Raise(p); }

    // ---- rows that only mean something to whoever has used the thing ----
    /// <summary>Games are named by one click on the page Games. What was named is listed here, also when that program is not running.</summary>
    public bool HasExtraGames => Services.Settings.ExtraGames.Count > 0;
    public bool HasNotGames => Services.Settings.NotGames.Count > 0;
    public bool UsesPanel => PanelUsed(Services.Settings);
    internal static bool PanelUsed(AppSettings s) => s.PanelInTray || s.PanelOpen || s.PanelPlace.Length > 0;
    /// <summary>Less is not worth a button.</summary>
    internal const long WorthCompacting = 20L << 20;
    private bool _canCompact;
    public bool CanCompact { get => _canCompact; private set => Set(ref _canCompact, value); }

    public bool TrayIcon
    {
        get => Services.Settings.TrayIcon;
        set { Services.Settings.TrayIcon = value; Save(); if (Main.Tray is { } t) t.Visible = value; }
    }

    public UpdateViewModel Update => Main.Update;
    public RelayCommand CheckUpdateCommand => Main.Update.CheckCommand;

    public string PingHost
    {
        get => Services.Settings.PingHost;
        set { Services.Settings.PingHost = (value ?? "").Trim(); Save(); }
    }

    private AutostartMode? _autostart;
    public List<Choice<AutostartMode>> AutostartChoices =>
        [new(AutostartMode.Off, Loc.T("autostart.off")), new(AutostartMode.User, Loc.T("autostart.user")), new(AutostartMode.Elevated, Loc.T("autostart.elevated"))];
    public Choice<AutostartMode> Autostart
    {
        get
        {
            _autostart ??= Volt.Desktop.Services.Autostart.Current();
            return AutostartChoices.First(c => c.Value == _autostart);
        }
        set
        {
            if (value is null || value.Value == _autostart) return;
            try
            {
                bool needsHelper = !Services.Elevated && (value.Value == AutostartMode.Elevated || _autostart == AutostartMode.Elevated);
                if (needsHelper)
                {
                    if (!Volt.Desktop.Services.Autostart.SetViaElevatedHelper(value.Value)) throw new UnauthorizedAccessException();
                    // The helper may also have written the per-user key under this account; make the result consistent.
                    if (value.Value != AutostartMode.Elevated) Volt.Desktop.Services.Autostart.Set(value.Value, elevated: false);
                }
                else Volt.Desktop.Services.Autostart.Set(value.Value, Services.Elevated);
                _autostart = Volt.Desktop.Services.Autostart.Current();
                if (value.Value != AutostartMode.Off && !Services.Settings.TrayIcon) TrayIcon = true;
            }
            catch (UnauthorizedAccessException)
            {
                Main.ShowBanner(Loc.T("autostart.needsAdmin"), error: true);
            }
            catch (Exception ex)
            {
                Main.ShowBanner(Loc.F("autostart.failed", ex.Message), error: true);
            }
            Raise();
        }
    }


    /// <param name="Stored">With the unit as it is measured: this is what an alert keeps, whatever the language is.</param>
    public sealed record MetricChoice(string Key, string Stored, string Unit)
    {
        public string Title => Loc.Said(Stored);
    }
    public sealed class AlertRow(CustomAlert alert, SettingsViewModel owner) : SpokenItem
    {
        public CustomAlert Alert => alert;
        public string Text => Loc.F(alert.Above ? "alert.rule.above" : "alert.rule.below", Loc.Said(alert.Title),
            alert.Threshold.ToString("0.##", Loc.Instance.Localizer.Culture), alert.Seconds);
        public RelayCommand RemoveCommand => new(() => owner.RemoveAlert(alert));
    }

    private MetricChoice? _newMetric;
    private bool _newAbove = true;
    private string _newThreshold = "";
    private int _newSeconds = 5;
    public List<MetricChoice> AlertMetrics => !Services.Hub.IsOpen ? [] : Services.Hub.Metrics
        .Select(m => new MetricChoice(m.Key, $"{Services.Hub.Devices.FirstOrDefault(d => d.Key == m.DeviceKey)?.Name ?? m.DeviceKey} — {SensorNames.Of(m, Services.Hub.Devices.FirstOrDefault(d => d.Key == m.DeviceKey)?.Kind ?? Volt.Core.Model.DeviceKind.Other)}{(m.Unit.Length > 0 ? $", {m.Unit}" : "")}", m.Unit))
        .OrderBy(c => c.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
    public MetricChoice? NewAlertMetric { get => _newMetric; set => Set(ref _newMetric, value); }
    public List<Choice<bool>> AlertConditions => [new(true, Loc.T("alert.above")), new(false, Loc.T("alert.below"))];
    public Choice<bool> NewAlertCondition { get => AlertConditions.First(c => c.Value == _newAbove); set { if (value is not null) _newAbove = value.Value; Raise(); } }
    public string NewAlertThreshold { get => _newThreshold; set => Set(ref _newThreshold, value ?? ""); }
    public int NewAlertSeconds { get => _newSeconds; set => Set(ref _newSeconds, Math.Clamp(value, 1, 600)); }
    public System.Collections.ObjectModel.ObservableCollection<AlertRow> AlertRows { get; } = [];
    public RelayCommand AddAlertCommand => _addAlert ??= new RelayCommand(AddAlert);
    private RelayCommand? _addAlert;

    private void RefreshAlerts()
    {
        AlertRows.Clear();
        foreach (var a in Services.Settings.CustomAlerts) AlertRows.Add(new AlertRow(a, this));
        RefreshSilenced(Services.Settings.SilencedAlerts);
        foreach (string p in new[] { nameof(OwnLimits), nameof(OwnLimitsText), nameof(CpuTemperatureCounts) }) Raise(p);
    }

    // ---- what the user does not want to hear any more ----
    public sealed record SilencedRow(string Text, RelayCommand AgainCommand) : SpokenRecord;
    public System.Collections.ObjectModel.ObservableCollection<SilencedRow> Silenced { get; } = [];
    public bool HasSilenced => Silenced.Count > 0;
    private void RefreshSilenced(IReadOnlyDictionary<string, SilencedAlert> silenced)
    {
        Silenced.Clear();
        foreach (var (key, s) in silenced.Where(s => s.Value.Holds(DateTime.UtcNow)))
            Silenced.Add(new(TextOf(key, s), new(() => { Services.Settings.SilencedAlerts.Remove(key); Services.Settings.Save(); RefreshAlerts(); })));
        Raise(nameof(HasSilenced));
    }

    internal static string TextOf(string key, SilencedAlert s) => s.UntilUtc is { } until
        ? Loc.F("settings.silenced.until", Warning.NameOf(key, s.Subject), until.ToLocalTime().ToString("d", Loc.Instance.Localizer.Culture)) : Warning.NameOf(key, s.Subject);

    /// <summary>Two silenced warnings and known limits, for design checks.</summary>
    public void ShowExample()
    {
        RefreshSilenced(new Dictionary<string, SilencedAlert> { ["cpu"] = new(), ["disk:x"] = new() { Subject = "Example HDD 2TB", UntilUtc = DateTime.UtcNow + Warning.PutOff } });
        _exampleLimits = new(90, new Dictionary<string, double> { ["x"] = 93 });
        foreach (string p in new[] { nameof(OwnLimitsText), nameof(CpuTemperatureCounts) }) Raise(p);
    }
    private TemperatureLimits? _exampleLimits;

    /// <summary>One number for all is too much for one processor and too little for another.</summary>
    public bool OwnLimits
    {
        get => Services.Settings.UsesOwnLimits;
        set { Services.Settings.AlertOwnLimits = value; Save(); foreach (string p in new[] { nameof(OwnLimits), nameof(CpuTemperatureCounts) }) Raise(p); }
    }
    public string OwnLimitsText => LimitsText(_exampleLimits ?? Services.Limits);
    internal static string LimitsText(TemperatureLimits limits) => Loc.F("settings.ownLimits.text",
        limits.Cpu is { } cpu ? $"{cpu:0} °C" : Loc.T("settings.ownLimits.unknown"),
        limits.Cards.Count > 0 ? string.Join(", ", limits.Cards.Values.Select(l => $"{l:0} °C")) : Loc.T("settings.ownLimits.unknown"));
    /// <summary>The number for the processor is only asked for when its own limit is not used or not known.</summary>
    public bool CpuTemperatureCounts => !(OwnLimits && (_exampleLimits ?? Services.Limits).Cpu is not null);

    private void AddAlert()
    {
        if (NewAlertMetric is null || !double.TryParse(NewAlertThreshold.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double threshold))
        {
            Main.ShowBanner(Loc.T("alert.invalid"), error: true);
            return;
        }
        string title = NewAlertMetric.Stored;
        Services.Settings.CustomAlerts.Add(new CustomAlert { MetricKey = NewAlertMetric.Key, Title = title, Above = _newAbove, Threshold = threshold, Seconds = NewAlertSeconds });
        Services.Settings.Save();
        if (!Services.Settings.Alerts) Alerts = true;
        RefreshAlerts();
    }

    public void RemoveAlert(CustomAlert alert)
    {
        Services.Settings.CustomAlerts.Remove(alert);
        Services.Settings.Save();
        RefreshAlerts();
    }

    public bool AlwaysAdmin
    {
        get => Services.Settings.WantsAdmin;
        set
        {
            Services.Settings.AlwaysAdmin = value;
            Services.Settings.AskAdmin = false;
            Save();
            // Turning it off removes the launcher task when Volt has the rights to do so.
            if (!value && Services.Elevated) { try { Volt.Desktop.Services.ElevatedLauncher.DeleteTask(); } catch (Exception) { } }
            Raise();
            Main.Overview.AdminAnswered();
        }
    }

    public bool CloseToTray { get => Services.Settings.CloseToTray; set { Services.Settings.CloseToTray = value; Services.Settings.CloseAsked = true; Save(); } }
    internal void RaiseCloseToTray() => Raise(nameof(CloseToTray));
    public bool PanelInTray { get => Services.Settings.PanelInTray; set { Services.Settings.PanelInTray = value; Save(); } }
    public bool Alerts { get => Services.Settings.Alerts; set { Services.Settings.Alerts = value; Save(); } }
    public bool AlertHardwareErrors { get => Services.Settings.AlertHardwareErrors; set { Services.Settings.AlertHardwareErrors = value; Save(); } }
    public double AlertCpuTemperature { get => Services.Settings.AlertCpuTemperature; set { Services.Settings.AlertCpuTemperature = Math.Round(value); Save(); } }
    public double AlertGpuTemperature { get => Services.Settings.AlertGpuTemperature; set { Services.Settings.AlertGpuTemperature = Math.Round(value); Save(); } }

    public string DataDirectory => Services.DataDirectory;
    public string Usage { get => _usage; private set => Set(ref _usage, value); }

    public List<Choice<int>> RetentionChoices => [new(0, Loc.T("retention.forever")), new(30, Loc.F("retention.days", 30)), new(90, Loc.F("retention.days", 90)), new(180, Loc.F("retention.days", 180)), new(365, Loc.F("retention.days", 365))];
    public Choice<int> Retention
    {
        get => RetentionChoices.FirstOrDefault(c => c.Value == Services.Settings.KeepSessionsDays) ?? RetentionChoices[0];
        set
        {
            if (value is null) return;
            Services.Settings.KeepSessionsDays = value.Value;
            Services.Settings.Save();
            Raise();
            if (value.Value > 0) _ = Main.ApplyRetentionAsync(ask: true);
        }
    }

    public RelayCommand CompactCommand => _compact ??= new RelayCommand(() => _ = CompactAsync(), () => !_compacting && !Main.IsRecording);
    private RelayCommand? _compact;
    private bool _compacting;

    private async Task CompactAsync()
    {
        _compacting = true;
        long before = Services.Database.SizeBytes();
        Main.ShowBanner(Loc.T("compact.running"));
        try
        {
            await Task.Run(Services.Database.Compact);
            long after = Services.Database.SizeBytes();
            Main.ShowBanner(Loc.F("compact.done", ValueFormatter.Bytes(before, Loc.Instance.Localizer.Culture), ValueFormatter.Bytes(after, Loc.Instance.Localizer.Culture)));
        }
        catch (Exception ex)
        {
            Main.ShowBanner(Loc.F("compact.failed", ex.Message), error: true);
        }
        finally
        {
            _compacting = false;
            OnShown();
        }
    }
    public string Version => Loc.F("settings.version", AppServices.AppVersion, Environment.Version);

    public override void OnShown()
    {
        RefreshAlerts();
        Raise(nameof(AlertMetrics));
        var culture = Loc.Instance.Localizer.Culture;
        int sessions = 0;
        try { sessions = Services.Database.ListSessions().Count; } catch (Exception) { }
        try { CanCompact = Services.Database.UnusedBytes() >= WorthCompacting; } catch (Exception) { }
        Raise(nameof(UsesPanel));
        RaiseGames();
        Usage = Loc.F("settings.usage", ValueFormatter.Bytes(Services.Database.SizeBytes(), culture), sessions);
    }

    public void OnRecordingChanged() => Raise(nameof(CanChangePeriod));

    public override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        OnShown();
    }

    private void ChangeFolder()
    {
        var dialog = new OpenFolderDialog { Title = Loc.T("settings.folder.pick") };
        if (dialog.ShowDialog() != true) return;
        try
        {
            string probe = Path.Combine(dialog.FolderName, ".volt-write-test");
            File.WriteAllText(probe, "");
            File.Delete(probe);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Main.ShowBanner(Loc.F("settings.folder.notWritable", ex.Message), error: true);
            return;
        }
        Services.Settings.DataDirectory = dialog.FolderName;
        Services.Settings.Save();
        Main.ShowBanner(Loc.T("settings.restartNeeded"));
    }

    /// <summary>Adds two synthetic, anonymous sessions ("before" and "after") so every screen can be tried at once.</summary>
    public async Task LoadDemoAsync()
    {
        long lastId = 0;
        await Task.Run(() =>
        {
            var start = DateTime.UtcNow.AddHours(-2);
            var before = DemoData.Create(hot: true, startUtc: start);
            var after = DemoData.Create(hot: false, startUtc: start.AddHours(1), seed: 11);
            before.Info.Name = Loc.T("demo.before");
            after.Info.Name = Loc.T("demo.after");
            before.Events.Add(new SessionEvent { Kind = EventKind.Marker, RuleId = RuleIds.Marker, StartMs = 300_000, EndMs = 300_000 });
            void Run(SessionData data, int number, long from, long to) => data.Events.Add(Volt.Core.Analysis.MeasuredRuns.Marker(number, Loc.F("testrun.name", number), from, to));
            Run(before, 1, 120_000, 210_000);
            Run(before, 2, 390_000, 480_000);
            Run(after, 1, 120_000, 210_000);
            var framesBefore = DemoFrames.Create(hot: true);
            var framesAfter = DemoFrames.Create(hot: false);
            before.Events.AddRange(Volt.Core.Analysis.FrameStats.StutterEvents(framesBefore.OffsetsMs, framesBefore.FrameMs));
            after.Events.AddRange(Volt.Core.Analysis.FrameStats.StutterEvents(framesAfter.OffsetsMs, framesAfter.FrameMs));
            long ImportWithFrames(SessionData data, (List<double> OffsetsMs, List<double> FrameMs) frames)
            {
                long id = Services.Database.ImportSession(data);
                Services.Database.AppendPresentFrames(id, frames.OffsetsMs.Select((o, i) =>
                    new Volt.Storage.VoltDatabase.PresentRow(o, frames.FrameMs[i], DemoFrames.GpuMs(frames.FrameMs[i]), frames.FrameMs[i] + 6, DemoFrames.CpuMs(frames.FrameMs[i]))).ToList());
                Services.Database.AppendActivity(id, DemoFrames.Activity(frames.OffsetsMs, frames.FrameMs));
                // A few of the long frames as the black box would have explained them.
                int n = 0;
                foreach (int i in Volt.Core.Analysis.FrameStats.StutterIndexes(frames.FrameMs).Where((_, k) => k % 4 == 0).Take(8))
                {
                    double ms = frames.FrameMs[i];
                    var finding = n++ % 4 == 3
                        ? new Volt.Core.Analysis.FreezeFinding("self", "demo-game.exe", "demo-game.exe", "", ["demo-game.exe"], ms, ms * 0.9, true, [new(Volt.Core.Analysis.ChainKind.Cpu, "demo-game.exe", ms * 0.9)])
                        : new Volt.Core.Analysis.FreezeFinding("diskOther", "demo-game.exe", "cloud-backup.exe", @"D:\Demo\textures.pak", ["demo-game.exe", "cloud-backup.exe"], ms, ms * 0.8, true,
                            [new(Volt.Core.Analysis.ChainKind.Disk, "cloud-backup.exe", ms * 0.8), new(Volt.Core.Analysis.ChainKind.Cpu, "demo-game.exe", ms * 0.2)]);
                    Services.Database.AddFreeze(id, start.AddMilliseconds(frames.OffsetsMs[i]), frames.OffsetsMs[i], finding);
                }
                Services.Database.SetFramesApp(id, "demo-game");
                return id;
            }
            ImportWithFrames(after, framesAfter);
            // The "before" session has events, so it is the one opened first.
            lastId = ImportWithFrames(before, framesBefore);
        });
        Services.NotifySessionsChanged();
        Main.Sessions.SelectSession(lastId);
        if (Main.CurrentPage is HubViewModel { CurrentPage: SessionsViewModel }) Main.ShowBanner(Loc.T("demo.loaded"));
        else Main.ShowBanner(Loc.T("demo.loaded"), false, Loc.T("demo.open"), () => Main.Navigate(Main.Sessions), Main.Sessions);
        OnShown();
    }

    /// <summary>A list as after half a year of playing, for design checks.</summary>
    internal async Task LoadManyAsync()
    {
        await Task.Run(() =>
        {
            string[] games = ["NightRacer", "Deep Harbour", "a-game-with-quite-a-long-name-win64-shipping", ""];
            for (int i = 0; i < 60; i++)
            {
                string game = games[i % 7 % 4];
                var start = DateTime.UtcNow.AddDays(-i * 3);
                var data = DemoData.Create(hot: false, durationSeconds: 120, seed: i, startUtc: start);
                data.Info.Name = Loc.F("session.gameName", game.Length > 0 ? game : Loc.T("record.marker"), start.ToLocalTime().ToString("g", Loc.Instance.Localizer.Culture));
                long id = Services.Database.ImportSession(data);
                if (game.Length == 0) continue;
                var (offsets, times) = DemoFrames.Create(hot: i % 3 == 0, durationSeconds: 60, seed: i);
                Services.Database.AppendPresentFrames(id, offsets.Select((o, k) => new Volt.Storage.VoltDatabase.PresentRow(o, times[k], 6, 20, 4)).ToList());
                Services.Database.SetFramesApp(id, game);
            }
        });
        Services.NotifySessionsChanged();
    }

    private async Task ReportProblemAsync()
    {
        try
        {
            var os = (await Task.Run(() => Services.Snapshot())).Os;
            string url = ProblemReport.Url(AppServices.AppVersion, $"{os.Name} {os.DisplayVersion} ({os.Build})", Services.Elevated, Services.KernelDriverAvailable);
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex) { Main.ShowBanner(ErrorText.Of(ex), error: true); }
    }

    private void OpenLicenses()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "THIRD_PARTY_NOTICES.md");
        if (File.Exists(path)) Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        else Main.ShowBanner(Loc.T("settings.noLicenses"));
    }
}
