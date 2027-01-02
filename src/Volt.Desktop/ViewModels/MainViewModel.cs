using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Volt.Core.Analysis;
using Volt.Core.Localization;
using Volt.Core.Model;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.Services;
using Volt.Storage;
using Volt.Windows.Inventory;

namespace Volt.Desktop.ViewModels;

public abstract class PageViewModel : ObservableObject
{
    protected PageViewModel(MainViewModel main) => Main = main;

    public MainViewModel Main { get; }
    public AppServices Services => Main.Services;

    /// <summary>Shown as a tab of a section: the page's own big title is hidden (the section shows it).</summary>
    public bool IsHosted { get; set; }

    /// <summary>Called every time the page becomes visible.</summary>
    public virtual void OnShown() { }

    /// <summary>Called about once a second while the page is visible.</summary>
    public virtual void OnTick() { }

    /// <summary>Whether <see cref="OnTick"/> is needed although nobody sees the page, because it watches over something that runs.</summary>
    public virtual bool TicksHidden => false;

    /// <summary>Called after the language changed, to rebuild texts produced in code.</summary>
    public virtual void OnLanguageChanged() => RaiseAll();

    protected static void Ui(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null) return;
        if (dispatcher.CheckAccess()) action();
        else dispatcher.BeginInvoke(action);
    }
}

public sealed class NavItem(string group, string key, string glyph, PageViewModel page) : ObservableObject
{
    public string Group { get; } = group;
    public string Key { get; } = key;
    public string Glyph { get; } = glyph;
    public PageViewModel Page { get; } = page;
    public string Title => Loc.T(Key);
    public string GroupTitle => Group.Length == 0 ? "" : Loc.T(Group);
    public void Refresh() { Raise(nameof(Title)); Raise(nameof(GroupTitle)); }
}

public sealed class MainViewModel : ObservableObject
{
    private readonly DispatcherTimer _timer;
    private NavItem? _selected;
    private string _banner = "";
    private bool _bannerIsError;
    private bool _compactNav;
    private bool _sensorsReady;
    private bool _busyRecording;
    private bool _autoRecording;
    private bool _autoOverlay;
    private bool _recordingCapture;
    private Views.OverlayWindow? _overlay;
    private GameWatcher? _games;

    public MainViewModel(AppServices services)
    {
        Services = services;
        _damage = new(services.Database.CheckAtNextStart);
        services.Database.Damaged += NoticeDamage;
        Overview = new OverviewViewModel(this);
        SystemPage = new SystemViewModel(this);
        Drivers = new DriversViewModel(this);
        Sensors = new SensorsViewModel(this);
        Sessions = new SessionsViewModel(this);
        Compare = new CompareViewModel(this);
        Benchmark = new BenchmarkViewModel(this);
        Stress = new StressViewModel(this);
        Latency = new LatencyViewModel(this);
        DriverDelay = new DriverDelayViewModel(this);
        Cleaner = new CleanerViewModel(this);
        Space = new SpaceViewModel(this);
        Health = new HealthViewModel(this);
        Crashes = new CrashesViewModel(this);
        Freeze = new FreezeViewModel(this);
        Disks = new DisksViewModel(this);
        Optimization = new OptimizationViewModel(this);
        Games = new GamesViewModel(this);
        Overclock = new OverclockViewModel(this);
        Memory = new MemoryViewModel(this);
        if (!services.Settings.OverlayGraph && services.Settings.OverlayItems is null)
            services.Settings.OverlayItems = OverlayLayout.Standard.Where(i => i != "graph").ToList();
        Overlay = new OverlayViewModel(this);
        DiskSpeed = new DiskSpeedViewModel(this);
        Recovery = new RecoveryViewModel(this);
        Search = new SearchViewModel(this);
        Settings = new SettingsViewModel(this);

        Trouble = new TroubleViewModel(this);
        Update = new UpdateViewModel(this);

        // Four sections named after what the user is looking for, then every tool directly in the side bar.
        var home = new HubViewModel(this, "nav.overview", new("nav.overview", Overview), new("nav.health", Health, behind: true));
        var games = new HubViewModel(this, "nav.records", new("nav.sessions", Sessions), new("nav.compare", Compare, behind: true), new("nav.games", Games, behind: true));
        var hardware = new HubViewModel(this, "nav.hardware", new("nav.system", SystemPage), new("nav.sensors", Sensors), new("nav.disks", Disks), new("nav.drivers", Drivers));
        var speed = new HubViewModel(this, "nav.benchmark", new("nav.benchmark", Benchmark), new("nav.latency", Latency, behind: true));
        Hubs = [home, games, hardware, speed];
        const string group = "", tools = "nav.tools";
        NavItems =
        [
            new NavItem(group, "nav.overview", "\uE80F", home),
            new NavItem(group, "nav.records", "\uE7FC", games),
            new NavItem(group, "nav.crashes", "\uE783", Crashes),
            new NavItem(group, "nav.hardware", "\uE7F8", hardware),
            new NavItem(tools, "nav.overlay", "\uE8A7", Overlay),
            new NavItem(tools, "nav.stress", "\uE73E", Stress),
            new NavItem(tools, "nav.memory", "\uE964", Memory),
            new NavItem(tools, "nav.overclock", "\uE7F4", Overclock),
            new NavItem(tools, "nav.benchmark", "\uEC4A", speed),
            new NavItem(tools, "nav.diskspeed", "\uE9D9", DiskSpeed),
            new NavItem(tools, "nav.dpc", "\uE767", DriverDelay),
            new NavItem(tools, "nav.space", "\uEDA2", Space),
            new NavItem(tools, "nav.recovery", "\uE81C", Recovery),
            new NavItem(tools, "nav.optimization", "\uE90F", Optimization),
            new NavItem(group, "nav.settings", "\uE713", Settings),
        ];
        NavFooter = [NavItems[^1]];
        NavView = new System.Windows.Data.ListCollectionView(NavItems) { Filter = o => o != NavFooter[0] };
        NavView.GroupDescriptions!.Add(new System.Windows.Data.PropertyGroupDescription(nameof(NavItem.GroupTitle)));
        // Leaving a section closes the page that was open behind its start page.
        HubViewModel? before = home;
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(SelectedNav)) return;
            var now = SelectedNav?.Page as HubViewModel;
            if (before != now && before is { IsBehind: true }) before.GoHome();
            before = now;
        };
        _selected = NavItems[0];
        Sessions.Initialize();

        if (!services.Settings.AutoRecordIntroduced)
        {
            services.Settings.AutoRecordGames = services.Settings.AutoRecordIntroduced = true;
            services.Settings.Save();
        }
        Background = new BackgroundRecording(services);
        ToggleRecordingCommand = new RelayCommand(ToggleRecording, () => SensorsReady && !_busyRecording);
        ToggleOverlayCommand = new RelayCommand(ToggleOverlay);
        GoToCommand = new RelayCommand(p =>
        {
            if (int.TryParse(p as string, out int n) && n >= 1 && n <= NavItems.Count) SelectedNav = NavItems[n - 1];
        });
        ShowHelpCommand = new RelayCommand(() =>
        {
            if (System.Windows.MessageBox.Show(Loc.T("help.shortcuts") + "\n\n" + Loc.T("help.guideAsk"), "Volt", System.Windows.MessageBoxButton.YesNo,
                    System.Windows.MessageBoxImage.Information, System.Windows.MessageBoxResult.No) == System.Windows.MessageBoxResult.Yes)
                OpenGuide();
        });
        OpenGuideCommand = new RelayCommand(OpenGuide);
        PcReportCommand = new RelayCommand(() => _ = SavePcReportAsync(), () => !_reportBusy);
        OpenPanelCommand = new RelayCommand(() =>
        {
            var existing = Application.Current.Windows.OfType<Views.PanelWindow>().FirstOrDefault();
            if (existing is not null) { existing.Raise(); return; }
            OpenPanel(activate: true);
        });
        SaveLastCommand = new RelayCommand(p => _ = SaveLastAsync(p is int m ? m : int.TryParse(p as string, out int n) ? n : 5), _ => Background.Running);
        AddMarkerCommand = new RelayCommand(() => AddMarker(), () => IsRecording);
        DismissBannerCommand = new RelayCommand(() => Banner = "");

        services.Recorder.AutoStopped += status => Ui(() => OnAutoStopped(status));
        Loc.Instance.LanguageChanged += () =>
        {
            foreach (var item in NavItems) { item.Refresh(); item.Page.OnLanguageChanged(); }
            NavView.Refresh();
            Trouble.Refresh();
            Update.OnLanguageChanged();
            RaiseAll();
        };

        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    public AppServices Services { get; }
    /// <summary>Null in runs that only make pictures or a report.</summary>
    public RunLog? RunLog { get; init; }
    public OverviewViewModel Overview { get; }
    public SystemViewModel SystemPage { get; }
    public DriversViewModel Drivers { get; }
    public SensorsViewModel Sensors { get; }
    public SessionsViewModel Sessions { get; }
    public CompareViewModel Compare { get; }
    public BenchmarkViewModel Benchmark { get; }
    public StressViewModel Stress { get; }
    public LatencyViewModel Latency { get; }
    public DriverDelayViewModel DriverDelay { get; }
    public CleanerViewModel Cleaner { get; }
    public SpaceViewModel Space { get; }
    public HealthViewModel Health { get; }
    public CrashesViewModel Crashes { get; }
    public FreezeViewModel Freeze { get; }
    public DisksViewModel Disks { get; }
    public OptimizationViewModel Optimization { get; }
    public SearchViewModel Search { get; }
    public GamesViewModel Games { get; }
    public OverclockViewModel Overclock { get; }
    public MemoryViewModel Memory { get; }
    public OverlayViewModel Overlay { get; }
    public DiskSpeedViewModel DiskSpeed { get; }
    public RecoveryViewModel Recovery { get; }
    public SettingsViewModel Settings { get; }
    public ObservableCollection<NavItem> NavItems { get; }
    public System.ComponentModel.ICollectionView NavView { get; }
    public IReadOnlyList<NavItem> NavFooter { get; }
    public TroubleViewModel Trouble { get; }
    public UpdateViewModel Update { get; }

    public RelayCommand ToggleRecordingCommand { get; }
    public RelayCommand AddMarkerCommand { get; }
    public RelayCommand DismissBannerCommand { get; }
    private readonly string? _stranger = Volt.Windows.SessionAccount.Stranger();
    /// <summary>Said all the time: whatever is personal on these pages belongs to somebody else.</summary>
    public string StrangerText => _stranger is { } name ? Loc.F("account.stranger", name) : "";
    public RelayCommand SaveLastCommand { get; }
    public RelayCommand ToggleOverlayCommand { get; }
    public RelayCommand PcReportCommand { get; }
    public RelayCommand GoToCommand { get; }
    public RelayCommand ShowHelpCommand { get; }
    public RelayCommand OpenGuideCommand { get; }

    /// <summary>Opens the task guide on GitHub in the browser (only on this explicit request).</summary>
    public void OpenGuide()
    {
        string file = Loc.Instance.Language == "ru" ? "GUIDE.ru.md" : "GUIDE.md";
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo($"https://github.com/Tort1k558/volt/blob/main/docs/{file}") { UseShellExecute = true }); }
        catch (Exception ex) { ShowBanner(ex.Message, error: true); }
    }
    private bool _reportBusy;

    private const int PackAfterDays = 30;
    /// <summary>Frames of old recordings are packed one recording at a time, and never beside a recording or a game.</summary>
    private async Task PackOldAsync()
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(2));
            foreach (long id in Services.Database.SessionsToPack(DateTime.UtcNow.AddDays(-PackAfterDays)))
            {
                while (IsRecording || Services.MemoryLow) await Task.Delay(TimeSpan.FromMinutes(1));
                Services.Database.PackFrames(id);
                Services.Database.PackReadings(id);
                await Task.Delay(TimeSpan.FromSeconds(2));
            }
        }
        catch (Exception) { /* they stay as they are until the next start */ }
    }

    /// <summary>Deletes recordings older than the retention setting. With <paramref name="ask"/> the user confirms first.</summary>
    public async Task ApplyRetentionAsync(bool ask)
    {
        int days = Services.Settings.KeepSessionsDays;
        if (days <= 0) return;
        var ids = await Task.Run(() => Services.Database.SessionsOlderThan(DateTime.UtcNow.AddDays(-days)));
        if (ids.Count == 0) return;
        if (ask && !Confirm.Ask(Loc.F("retention.confirm", ids.Count, days))) return;
        await Task.Run(() => { foreach (long id in ids) Services.Database.DeleteSession(id); });
        Services.NotifySessionsChanged();
        ShowBanner(Loc.F("retention.done", ids.Count, days));
    }

    public async Task SavePcReportAsync()
    {
        if (SaveDialog.Ask("HTML|*.html", $"volt-pc-report-{DateTime.Now:yyyy-MM-dd}.html") is not { } fileName) return;
        _reportBusy = true;
        ShowBanner(Loc.T("report.pc.building"));
        try
        {
            string html = await PcReport.BuildAsync(this);
            await Task.Run(() => Volt.Core.Files.WholeFile.Text(fileName, html));
            ShowBanner(Loc.F("common.saved", fileName));
            if (Environment.GetEnvironmentVariable("VOLT_SAVE_PATH") is null) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(fileName) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowBanner(Loc.F("common.saveFailed", ex.Message), error: true);
        }
        finally
        {
            _reportBusy = false;
        }
    }
    public RelayCommand OpenPanelCommand { get; }
    /// <summary>Replaceable for checks.</summary>
    internal Func<Views.PanelWindow>? MakePanel { get; set; }
    internal Func<List<(PixelRect Whole, PixelRect Work, bool First)>> PanelMonitors { get; set; } = Views.PanelWindow.Monitors;
    /// <summary>Volt was started unseen, for example together with Windows.</summary>
    public bool StartedInTray { get; set; }

    private void OpenPanel(bool activate)
    {
        var panel = MakePanel?.Invoke() ?? new Views.PanelWindow(Services, PanelMonitors);
        panel.ShowActivated = activate;
        panel.Show();
        if (!activate) panel.StayBehind();
    }

    /// <summary>A screen in the case should not have to be set up again after every start. Whatever goes wrong with it, Volt itself starts.</summary>
    internal void PanelAtStart()
    {
        var s = Services.Settings;
        try
        {
            if (PanelLayout.ComesBack(s.PanelOpen, StartedInTray, s.PanelInTray, s.PanelPlace, PanelMonitors().Select(m => m.Whole).ToList())) OpenPanel(activate: false);
        }
        catch (Exception ex)
        {
            s.PanelOpen = false; // not again at every start
            s.Save();
            ShowBanner(Loc.F("panel.failed", ex.Message), error: true);
        }
    }
    public bool OverlayVisible => _overlay is not null;
    /// <summary>Which of the keys that work everywhere are of use at the moment has changed.</summary>
    public event Action? KeysChanged;
    internal void RaiseKeysChanged() => KeysChanged?.Invoke();
    internal bool WatchesGames => _games is not null;
    internal bool GameRuns => _games?.CurrentGame is not null;
    /// <summary>When Volt does not look for games it cannot know, and the key for the overlay stays.</summary>
    internal static (bool Marker, bool Overlay) UsefulKeys(bool recording, bool overlayVisible, bool watchesGames, bool gameRuns) => (recording, overlayVisible || gameRuns || !watchesGames);
    public void ApplyOverlaySettings() => _overlay?.ApplySettings();

    /// <summary>0 for checks that must not show anything on the desktop.</summary>
    internal double OverlayOpacity { get; set; } = 1;
    internal Views.OverlayWindow? OverlayWindow => _overlay;

    public void ToggleOverlay()
    {
        if (_overlay is null)
        {
            _overlay = new Views.OverlayWindow(Services) { Opacity = OverlayOpacity };
            _overlay.ExclusiveSeen += SayCovered;
            _overlay.Show();
            if (!Services.AcquireCapture() && Services.Settings.CaptureFrames) ShowBanner(Loc.T("overlay.noPresentMon"));
        }
        else
        {
            _overlay.Close();
            _overlay = null;
            Services.ReleaseCapture();
        }
        Raise(nameof(OverlayVisible));
        KeysChanged?.Invoke();
        Overlay.OnVisibleChanged();
    }
    private string _coveredGame = "";
    private readonly HashSet<int> _coverTold = [];
    /// <summary>Only for a game Volt has recognised as one: a sound in the middle of a film or a meeting in full screen helps nobody.</summary>
    internal static bool CoverSounds(bool certain, int? program, int? game) => certain && program is not null && program == game;
    /// <param name="certain">Seen in the frames of the game; otherwise Windows only says that some program has asked for that mode.</param>
    private void SayCovered(bool certain)
    {
        int? program = Services.Frames.CurrentTarget;
        string game = Services.Frames.CurrentTargetName ?? Loc.T("games.unknownApp");
        // The overlay may be closed and opened again during one game.
        if (!_coverTold.Add(program ?? 0)) return;
        ShowBanner(Loc.F(certain ? "overlay.covered" : "overlay.exclusive", game));
        if (!CoverSounds(certain, program, FollowedGame)) return;
        // Nothing can be shown over such a game. A sound tells that the key has been heard, and the words come when the game is over.
        System.Media.SystemSounds.Asterisk.Play();
        _coveredGame = game;
    }

    private string TakeCovered()
    {
        string text = _coveredGame.Length > 0 ? Loc.F("overlay.covered", _coveredGame) : "";
        _coveredGame = "";
        return text;
    }

    public BackgroundRecording Background { get; }
    public TrayService? Tray { get; set; }
    public bool BackgroundRunning => Background.Running;
    public bool CanSaveLast => Background.Running && Background.ElapsedMs >= 60_000;
    /// <summary>Until then both buttons would save the same.</summary>
    public bool CanSaveMore => Background.Running && Background.ElapsedMs >= 360_000;
    public string BackgroundText => Background.Running
        ? Loc.F("background.on", Services.Settings.BackgroundMinutes)
        : Loc.T(_noRoom ? "background.noRoom" : "background.off");
    private readonly Volt.Core.Sampling.KeepAwake _awake = new("Volt: a check or a search is running");
    /// <summary>Work people start and leave alone. A recording does not count: it may end with the sleep.</summary>
    internal bool LongWork => Memory.MemRunning || Stress.AnyRunning || Recovery.Running || Space.Working || Space.Map.Busy || Benchmark.Running || DiskSpeed.Running
        || Latency.Running || DriverDelay.Running || Optimization.Busy || Drivers.Updates.Busy;
    private bool _noRoom, _lookingForRoom;
    private int _ticks;

    /// <summary>Once a minute: the rolling recording comes back when there is room again.</summary>
    private async Task LookForRoomAsync(bool force = false)
    {
        if (_lookingForRoom || !(_started || force) || Background.Running || !Services.Settings.BackgroundRecording) return;
        _lookingForRoom = true;
        try { _noRoom = await Task.Run(() => { if (!Background.HasRoom) return true; Background.Start(); return false; }); }
        catch (Exception ex) { NoticeDamage(ex); /* anything else: next minute */ }
        finally { _lookingForRoom = false; }
    }
    private bool _started;
    private readonly DamageWatch _damage;

    /// <summary>For every place that reads or writes recordings and goes on without them when that fails.</summary>
    internal void NoticeDamage(Exception error)
    {
        // At the start other notices would cover it; there it is told at the end.
        if (_damage.Notice(error) && _started) Ui(TellDamage);
    }
    private void TellDamage() => ShowBanner(Loc.T("db.damagedNow"), error: true);

    public NavItem? SelectedNav
    {
        get => _selected;
        set
        {
            if (value is null || !Set(ref _selected, value)) return;
            LeavePage();
            Raise(nameof(SelectedAbove));
            Raise(nameof(SelectedBelow));
            Raise(nameof(CurrentPage));
            value.Page.OnShown();
        }
    }

    // The side bar consists of two lists. Each gets only what it holds: a list that is told to select something foreign keeps
    // its old selection, and then two entries look selected.
    public NavItem? SelectedAbove { get => _selected is { } s && !NavFooter.Contains(s) ? s : null; set { if (value is not null) SelectedNav = value; } }
    public NavItem? SelectedBelow { get => _selected is { } s && NavFooter.Contains(s) ? s : null; set { if (value is not null) SelectedNav = value; } }

    // ---- closing the window for the first time ----
    private bool _askClose;
    public bool AskClose { get => _askClose; set => Set(ref _askClose, value); }
    private RelayCommand? _closeAnswer;
    /// <summary>"tray", "exit" or anything else for staying.</summary>
    public RelayCommand CloseAnswerCommand => _closeAnswer ??= new RelayCommand(p =>
    {
        string answer = p as string ?? "";
        if (answer is "tray" or "exit")
        {
            Services.Settings.CloseToTray = answer == "tray";
            Services.Settings.CloseAsked = true;
            Services.Settings.Save();
            Settings.RaiseCloseToTray();
        }
        AskClose = false;
        if (answer is "tray" or "exit") Application.Current?.MainWindow?.Close();
    });

    public PageViewModel CurrentPage => _selected?.Page ?? Overview;

    public bool CompactNav { get => _compactNav; set => Set(ref _compactNav, value); }

    public bool SensorsReady
    {
        get => _sensorsReady;
        private set { if (Set(ref _sensorsReady, value)) CommandRefresh(); }
    }

    public string Banner
    {
        get => _banner;
        set { if (Set(ref _banner, value)) Raise(nameof(HasBanner)); }
    }

    public bool BannerIsError { get => _bannerIsError; set => Set(ref _bannerIsError, value); }
    public bool HasBanner => _banner.Length > 0;

    public bool IsRecording => Services.Recorder.IsRecording;
    public string RecordingTime => ValueFormatter.Duration(Services.Recorder.ElapsedMs);
    public string RecordHint => IsRecording ? "Ctrl+R" : Loc.T("record.hint");
    public string RecordButtonText => IsRecording ? Loc.T("record.stop") : Loc.T("record.start");

    /// <summary>Where the banner leads to; null = nowhere.</summary>
    public RelayCommand? BannerCommand { get; private set; }
    public string BannerAction { get; private set; } = "";

    public void ShowBanner(string text, bool error = false) => ShowBanner(text, error, "", null);

    private bool _bannerOfPage;
    /// <summary>An error that concerns only the page that is open; it goes with the page.</summary>
    public void ShowPageBanner(string text)
    {
        ShowBanner(text, error: true);
        _bannerOfPage = true;
    }
    public void LeavePage()
    {
        if (_bannerOfPage || (_bannerLeadsTo is { } goal && (CurrentPage is HubViewModel hub ? hub.Contains(goal) : ReferenceEquals(goal, CurrentPage)))) Banner = "";
        _bannerOfPage = false;
    }

    private PageViewModel? _bannerLeadsTo;
    /// <param name="leadsTo">The page behind the button: once its section is open, by whatever way, the banner has nothing more to say.</param>
    public void ShowBanner(string text, bool error, string action, Action? go, PageViewModel? leadsTo = null)
    {
        _bannerOfPage = false;
        _bannerLeadsTo = leadsTo;
        BannerIsError = error;
        BannerAction = action;
        BannerCommand = go is null ? null : new RelayCommand(() => { Banner = ""; go(); });
        Raise(nameof(BannerAction));
        Raise(nameof(BannerCommand));
        Banner = text;
    }

    public IReadOnlyList<HubViewModel> Hubs { get; }

    /// <summary>Opens a page: directly from the side bar, or the section that holds it with its tab selected.</summary>
    public void Navigate(PageViewModel page)
    {
        // Cleanup is a tab inside "Disk space".
        if (page == Cleaner) { Space.Tab = SpaceViewModel.CleanupTab; page = Space; }
        if (page == Freeze) page = Crashes;
        if (NavItems.FirstOrDefault(n => n.Page == page) is { } direct) { SelectedNav = direct; return; }
        if (Hubs.FirstOrDefault(h => h.Contains(page)) is not { } hub) return;
        hub.Show(page);
        SelectedNav = NavItems.First(n => n.Page == hub);
    }

    /// <summary>"nav.sessions" or "sessions" → the page, whether it is a side-bar entry or a section tab.</summary>
    public PageViewModel? FindPage(string key)
    {
        if (!key.StartsWith("nav.", StringComparison.Ordinal)) key = "nav." + key;
        if (key == "nav.cleaner") return Cleaner;
        if (key == "nav.freeze") return Crashes;
        if (key == "nav.overview") return Overview;
        return NavItems.FirstOrDefault(n => n.Key == key)?.Page
            ?? Hubs.SelectMany(h => h.Sections).FirstOrDefault(s => s.Key == key)?.Page;
    }

    /// <summary>The button of a finding, see <see cref="HealthAction"/>.</summary>
    public void Follow(string target)
    {
        switch (target)
        {
            case "startup": Optimization.SelectedTab = OptimizationViewModel.StartupTab; Navigate(Optimization); return;
            case "pagefile": Optimization.SelectedTab = OptimizationViewModel.PageFileTab; Navigate(Optimization); return;
            case "access": Overview.AccessCommand.Execute(null); return;
            case "nav.space": Space.Tab = 0; break;
        }
        if (FindPage(target) is { } page) { Navigate(page); return; }
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { ShowBanner(ex.Message, error: true); }
    }

    /// <summary>A click on a warning leads to the page with the answer to it.</summary>
    public void ShowWarning(Warning w)
    {
        if (FindPage(Warning.PageOf(w.Key)) is not { } page) return;
        Navigate(page);
        if (page != Sensors) return;
        if (w.Key.StartsWith("custom:", StringComparison.Ordinal) && Services.Hub.Metrics.FirstOrDefault(m => w.Key.StartsWith("custom:" + m.Key, StringComparison.Ordinal)) is { } own) Sensors.FocusDevice(own.DeviceKey, own.Name);
        else { Sensors.FocusDevice(null); Sensors.KindIndex = w.Key.StartsWith("fan:", StringComparison.Ordinal) ? 2 : 1; }
    }

    /// <summary>Opens sensors in the background; the window is usable immediately.</summary>
    public async Task StartSensorsAsync()
    {
        try
        {
            await Task.Run(() =>
            {
                Services.Hub.Open();
                Services.Hub.Start();
            });
            SensorsReady = true;
            Freeze.Apply();
            _ = Update.CheckDailyAsync();
            if (Services.Elevated) _ = Task.Run(() => Volt.Windows.Latency.DiskTracer.EndLeftOver(Path.GetTempPath()));
            Overview.OnSensorsReady();
            Sensors.OnSensorsReady();
            PanelAtStart();
            // The PC froze while the graphics card was being tuned: factory settings before anything else.
            string tuning = GpuTunePanel.MarkerPath(Services);
            if (Volt.Gpu.GpuTuneGuard.Interrupted(tuning))
            {
                // What was set before that is gone as well, and not worth a second message.
                if (Services.Settings.GpuTuned is not null) { Services.Settings.GpuTuned = null; Services.Settings.Save(); }
                ShowBanner(Loc.T(await Task.Run(() => Volt.Gpu.GpuTuneGuard.Recover(tuning, TimeSpan.FromSeconds(20))) ? "tune.recovered" : "tune.notRecovered"));
            }
            // The PC went down while a driver was being installed: the user's block of Windows Update comes back.
            if (Services.Elevated) try { if (await Task.Run(Volt.Windows.Drivers.DriverUpdater.RecoverBlock)) ShowBanner(Loc.T("drvupd.blockBack")); } catch (Exception) { /* the next start tries again */ }
            if (await Task.Run(Space.FinishInterruptedMoves) is { } folder) ShowBanner(folder);
            else if (await Task.Run(Space.OpenToTell) > 0) ShowBanner(Loc.T("space.open.banner"), false, Loc.T("space.open.look"), () => { Space.Tab = 0; Navigate(Space); }, Space);
            // The rolling recording of the previous run survived only if the app or Windows stopped unexpectedly.
            var end = RunLog?.Unfinished is { } alive ? await Task.Run(() => Volt.Desktop.Services.RunLog.Judge(alive)) : null;
            if (end is not null) RunLog!.Note(end);
            var memory = await Task.Run(() => Memory.TakeOver(end));
            // Only when the PC itself went down, or nobody knows, are these the minutes before a crash of the PC.
            string name = Loc.T(end is null or { Kind: "pc" or "unknown" } ? "background.crashName" : "background.stopName");
            var kept = await Task.Run(() => BackgroundRecording.RecoverAfterCrash(Services, name));
            if (kept.Count > 0) Services.NotifySessionsChanged();
            if (kept.Count > 0 || end is { Kind: "crashed" })
            {
                // After a crash of the PC the answer is on the page about crashes, not in the charts of a recording.
                bool pc = kept.Count > 0 && end is null or { Kind: "pc" or "unknown" };
                ShowBanner(Loc.F("run.end." + (end?.Kind ?? "unknown"), end?.Detail ?? "") + (kept.Count > 0 ? " " + Loc.T(pc ? "background.recovered.pc" : "background.recovered") : ""), end is { Kind: "crashed" },
                    pc ? Loc.T("banner.whatHappened") : "", pc ? () => Navigate(Crashes) : null, pc ? Crashes : null);
            }
            if (memory is not null) ShowBanner(memory, error: true);
            if (Services.Settings.Damage is { Length: > 0 } damage) ShowBanner(Loc.T("settings.damaged." + damage), error: damage == "lost");
            if (Stress.Interrupted(end) is { } interrupted) ShowBanner(interrupted, error: true);
        }
        catch (Exception ex)
        {
            ShowBanner(Loc.F("banner.sensorsFailed", ex.Message), error: true);
        }

        // Sessions that were left "recording" by a crash are closed and analysed.
        try
        {
            int recovered = await Task.Run(() =>
            {
                var stale = Services.Database.ListSessions().Where(s => s.Status == SessionStatus.Recording).Select(s => s.Id).ToList();
                int n = Services.Database.RecoverInterrupted();
                foreach (long id in stale) SessionAnalyzer.Analyze(Services.Database, id);
                return n;
            });
            if (recovered > 0)
            {
                ShowBanner(Loc.F("banner.recovered", recovered));
                Services.NotifySessionsChanged();
            }
        }
        catch (Exception)
        {
            // Recovery is best effort; the sessions stay listed either way.
        }

        // Remember the configuration when it changed since the last start (hardware, BIOS, Windows, drivers).
        _ = Task.Run(() =>
        {
            try
            {
                if (Services.Database.AddConfigIfChanged(Services.Snapshot(refresh: true, includeDrivers: true)))
                    Ui(SystemPage.RefreshIfLoaded);
            }
            catch (Exception) { /* history is optional */ }
        });

        try { await ApplyRetentionAsync(ask: false); } catch (Exception) { }
        _ = Task.Run(PackOldAsync);
        if (Services.Settings.FolderMissing) ShowBanner(Loc.F("db.folderMissing", Services.Settings.DataDirectory), error: true);
        if (Services.Database.InMemory) ShowBanner(Services.Database.FolderLocked ? Loc.F("db.noWrite", System.IO.Path.GetDirectoryName(Services.Database.FilePath) ?? "") : Loc.T("db.noRoom"), error: true);
        if (AppServices.BrokenDatabase is { } broken) ShowBanner(Loc.F("db.recovered", System.IO.Path.GetFileName(broken)), error: true);

        // Only now, after recovery, start the rolling recording and the game watcher.
        try
        {
            ApplyGameWatcher();
            if (SensorsReady) await LookForRoomAsync(force: true);
            _started = true;
            if (_damage.Found) TellDamage();
            Raise(nameof(BackgroundRunning)); Raise(nameof(CanSaveLast)); Raise(nameof(CanSaveMore));
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
        catch (Exception)
        {
            // Recovery is best effort; the sessions stay listed either way.
        }
    }

    private void Tick()
    {
        if (IsRecording) Raise(nameof(RecordingTime));
        Raise(nameof(BackgroundText));
        Raise(nameof(BackgroundRunning)); Raise(nameof(CanSaveLast)); Raise(nameof(CanSaveMore));
        Tray?.Tick();
        if (++_ticks % 60 == 0) _ = LookForRoomAsync();
        _awake.Active = LongWork;
        bool seen = Application.Current?.MainWindow is { IsVisible: true, WindowState: not WindowState.Minimized };
        if (seen || CurrentPage.TicksHidden) CurrentPage.OnTick();
    }

    private static void Ui(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null) return;
        if (dispatcher.CheckAccess()) action();
        else dispatcher.BeginInvoke(action);
    }

    private static void CommandRefresh() => System.Windows.Input.CommandManager.InvalidateRequerySuggested();

    public void ToggleRecording()
    {
        if (IsRecording) _ = StopRecordingAsync();
        else _ = StartRecordingAsync();
    }

    public void ApplyGameWatcher(bool force = false)
    {
        bool needed = Services.Settings.AutoRecordGames || Services.Settings.OverlayOnGame || force
            || Services.Settings.GameProfiles.Values.Any(p => p.Record == true || p.Overlay == true);
        if (needed && _games is null)
        {
            _games = new GameWatcher(() => Services.Settings.ExtraGames, () => Services.Settings.NotGames);
            _games.GameStarted += (game, pid) => Ui(() => { KeysChanged?.Invoke(); OnGameStarted(game, pid); });
            _games.GameStopped += game => Ui(() => { OnGameStopped(game); KeysChanged?.Invoke(); });
        }
        else if (!needed && _games is not null)
        {
            _games.Dispose();
            _games = null;
        }
        KeysChanged?.Invoke();
    }

    /// <summary>The process that is followed as the game at the moment.</summary>
    internal int? FollowedGame => _games?.CurrentPid;

    /// <summary>The user has said what is a game and what is not.</summary>
    internal void OnGamesNamed()
    {
        ApplyGameWatcher();
        _games?.LookSoon();
        Settings.RaiseGames();
    }

    private async void OnGameStarted(string game, int pid)
    {
        string file = GameRules.NameOf(GameWatcher.PathOf(pid) ?? game);
        bool record = Services.Settings.ShouldRecord(game, file), overlay = Services.Settings.ShouldShowOverlay(game, file);
        // A recording started by hand has not found its game yet: this is it.
        if (IsRecording && !_autoRecording && Services.Frames.TargetOpen) Services.Frames.FixedTarget = pid;
        if (!record && !overlay) return;
        var hog = Task.Run(() => VideoMemoryHog(pid));
        if (overlay && _overlay is null)
        {
            Services.Frames.FixedTarget = pid;
            ToggleOverlay();
            _autoOverlay = true;
        }
        if (overlay) _ = hog.ContinueWith(h => { if (h.Result is { } u) Services.Notice = (Loc.F("overlay.gpuHeld", u.Name, Gb(u)), DateTime.UtcNow.AddSeconds(30)); }, TaskScheduler.Default);
        if (!record || IsRecording || _busyRecording) return;
        Services.Frames.FixedTarget = pid;
        await StartRecordingAsync(Loc.F("session.gameName", game, DateTime.Now.ToString("g", Loc.Instance.Localizer.Culture)));
        _autoRecording = IsRecording;
        if (!_autoRecording) return;
        string text = Loc.F("game.started", game);
        if (await hog is { } held) text += "\n" + Loc.F("game.started.gpuHeld", held.Name, Gb(held));
        Tray?.Notify(text);
    }

    private static string Gb(GpuUser u) => (u.MemoryMB / 1024).ToString("0.0", Loc.Instance.Localizer.Culture);

    /// <summary>Said when the game starts: afterwards it is too late to close the program.</summary>
    private GpuUser? VideoMemoryHog(int game)
    {
        try
        {
            var metrics = Services.Hub.Metrics;
            var live = Services.Hub.Live.Snapshot();
            double total = 0;
            for (int i = 0; i < metrics.Count && i < live.Length; i++)
                if (metrics[i].Role == MetricRole.GpuMemoryTotal && live[i].Status == SampleStatus.Ok) total = Math.Max(total, live[i].Value);
            return GpuUse.Hog(Volt.Windows.Frames.GpuUsers.MemoryNow(game), total);
        }
        catch (Exception) { return null; }
    }

    private void OnGameStopped(string game)
    {
        if (_autoOverlay && _overlay is not null)
        {
            ToggleOverlay();
            _autoOverlay = false;
        }
        if (!IsRecording) Services.Frames.FixedTarget = null; // otherwise the next program would be compared with a process that is gone
        if (!_autoRecording || !IsRecording) { if (TakeCovered() is { Length: > 0 } covered) Tray?.Notify(covered); return; }
        _autoRecording = false;
        _ = FinishGameAsync(game);
    }

    /// <summary>The answer comes to the user: how it ran and what got in the way.</summary>
    private async Task FinishGameAsync(string game)
    {
        long id = Services.Recorder.SessionId;
        await StopRecordingAsync();
        var (stats, freezes) = await Task.Run(() => (Services.Database.FrameStatsCached(id), Services.Database.ListFreezes(id)));
        string hidden = TakeCovered() is { Length: > 0 } covered ? "\n" + covered : "";
        if (stats is not { HasData: true } s) { Tray?.Notify(Loc.F("game.stopped", game) + hidden); return; }
        var culprit = freezes.Select(f => f.Finding).Where(f => f.Blames).GroupBy(f => f.Culprit, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).FirstOrDefault();
        string text = Loc.F("game.result", game, s.AverageFps.ToString("0", Loc.Instance.Localizer.Culture), s.Stutters);
        if (culprit is not null && culprit.Count() * 2 >= freezes.Count) text += " " + Loc.F("game.result.culprit", FreezeReport.Friendly(culprit.Key));
        Tray?.Notify(text + hidden);
    }

    public async Task SaveLastAsync(int minutes)
    {
        if (!Background.Running) return;
        ShowBanner(Loc.T("background.saving"));
        long? id = await Task.Run(() => Background.SaveLast(minutes, Loc.F("background.savedName", minutes, DateTime.Now.ToString("g", Loc.Instance.Localizer.Culture))));
        if (id is null) { ShowBanner(Loc.T("background.nothing")); return; }
        Services.NotifySessionsChanged();
        Sessions.SelectSession(id.Value);
        Navigate(Sessions);
        ShowBanner(Loc.F("background.saved", minutes));
    }

    public async Task StartRecordingAsync() => await StartRecordingAsync(null);

    public async Task StartRecordingAsync(string? name)
    {
        if (IsRecording || _busyRecording) return;
        _busyRecording = true;
        CommandRefresh();
        try
        {
            var hub = Services.Hub;
            await Task.Run(() =>
            {
                var snapshot = Services.Snapshot(refresh: true, includeDrivers: true);
                var info = new SessionInfo
                {
                    Name = name ?? Loc.F("session.defaultName", DateTime.Now.ToString("g", Loc.Instance.Localizer.Culture)),
                    StartedUtc = DateTime.UtcNow,
                    PeriodMs = hub.PeriodMs,
                    AppVersion = AppServices.AppVersion,
                    Snapshot = snapshot,
                };
                (_runs, _lastRun) = (0, default);
                Services.Run.Reset();
                Services.Frames.Recording = true;
                Services.Recorder.Start(info, hub.Devices, hub.Metrics);
                hub.RefreshSlowSources();
                _recordingCapture = Services.AcquireCapture();
                if (_recordingCapture) { Services.Activity.Start(); Services.GpuUsers.Start(); Services.BlackBox.BeginGame(); }
            });
            Banner = "";
        }
        catch (IOException)
        {
            ShowBanner(Loc.T("banner.noSpace"), error: true);
        }
        catch (Exception ex)
        {
            ShowBanner(Loc.F("banner.recordFailed", ex.Message), error: true);
            NoticeDamage(ex);
            if (Volt.Storage.VoltDatabase.IsDamage(ex)) TellDamage(); // says what to do, also the second time
        }
        finally
        {
            _busyRecording = false;
            if (!IsRecording) Services.Frames.Recording = false;
            OnRecordingStateChanged();
        }
    }

    public async Task StopRecordingAsync(bool openSession = true)
    {
        if (!IsRecording || _busyRecording) return;
        _busyRecording = true;
        CommandRefresh();
        long id = Services.Recorder.SessionId;
        try
        {
            string? app = Services.Frames.CurrentTargetName;
            EndRunWithRecording();
            await Task.Run(() => Services.Recorder.Stop());
            long offsetBase = Services.Recorder.OffsetBaseMs;
            await Task.Run(() => { ReleaseRecordingCapture(); Services.BlackBox.EndGame(id, offsetBase); });
            Services.Frames.FixedTarget = null;
            Services.Frames.Recording = false;
            if (app is not null) Services.Database.SetFramesApp(id, app);
            OnRecordingStateChanged();
            await AnalyzeAndOpenAsync(id, openSession);
        }
        finally
        {
            _busyRecording = false;
            OnRecordingStateChanged();
        }
    }

    private async Task AnalyzeAndOpenAsync(long id, bool openSession = true)
    {
        await Task.Run(() => SessionAnalyzer.Analyze(Services.Database, id, data =>
        {
            var events = SystemEventCollector.Collect(data.FrameUtcMs, data.FrameOffsetsMs);
            var frames = Services.Database.LoadFrameTimings(id);
            events.AddRange(FrameStats.StutterEvents(frames.Select(f => f.OffsetMs).ToList(), frames.Select(f => f.FrameMs).ToList()));
            return events;
        }));
        Services.NotifySessionsChanged();
        if (!openSession) return;
        Sessions.SelectSession(id);
        Navigate(Sessions);
    }

    private void ReleaseRecordingCapture()
    {
        Services.Activity.Stop();
        try
        {
            Services.Database.SaveGpuUsers(Services.Recorder.SessionId, Services.GpuUsers.Stop());
            Services.Database.SaveWrongCard(Services.Recorder.SessionId, GameCard.Judge(Services.GpuUsers.GameByCard, Volt.Gpu.GpuFeatures.Cards(), Volt.Gpu.GpuFeatures.SharesMemory));
        }
        catch (Exception) { /* an addition to the recording */ }
        if (!_recordingCapture) return;
        _recordingCapture = false;
        Services.ReleaseCapture();
    }

    private void OnAutoStopped(SessionStatus status)
    {
        if (Services.Frames.CurrentTargetName is { } app) try { Services.Database.SetFramesApp(Services.Recorder.SessionId, app); } catch (Exception) { }
        Services.Frames.Recording = false;
        ReleaseRecordingCapture();
        long stopped = Services.Recorder.SessionId, start = Services.Recorder.OffsetBaseMs;
        _ = Task.Run(() => Services.BlackBox.EndGame(stopped, start));
        OnRecordingStateChanged();
        ShowBanner(status == SessionStatus.StoppedLowDisk ? Loc.T("banner.stoppedLowDisk") : Loc.T("banner.stoppedError"), error: true);
        _ = AnalyzeAndOpenAsync(Services.Recorder.SessionId);
    }

    private void OnRecordingStateChanged()
    {
        // The drive is full or failed: nothing more can be kept.
        if (!IsRecording && Services.Run.Running) Services.Run.Reset();
        Raise(nameof(IsRecording));
        Raise(nameof(RecordingTime));
        Raise(nameof(RecordButtonText));
        Raise(nameof(RecordHint));
        Services.NotifyRecordingChanged();
        KeysChanged?.Invoke();
        Settings.OnRecordingChanged();
        CommandRefresh();
    }

    public void AddMarker(string label = "")
    {
        DriverDelay.Mark(); // the same key says "now it crackled" while driver delays are measured
        if (!IsRecording) return;
        Services.Recorder.AddMarker(label);
        ShowBanner(Loc.F("banner.marker", RecordingTime));
    }

    // ---- a test run inside of a recording ----
    private int _runs;
    private FrameStatistics _lastRun;

    /// <summary>
    /// The first press begins a run, the second ends it and tells the result at once. An hour of playing with menus and loading
    /// screens in it cannot be compared with another hour; the same minute of the same place can.
    /// </summary>
    public void ToggleRun()
    {
        if (!IsRecording) return;
        double now = Volt.Windows.Frames.PresentMonCapture.NowQpcMs();
        if (Services.Run.Running) _ = FinishRunAsync(now);
        else if (Services.Run.Begin(now)) SayRun(Loc.T("testrun.begun"));
    }

    private async Task FinishRunAsync(double now)
    {
        if (Services.Run.End(now) is not { } span) { SayRun(Loc.F("testrun.short", (int)(MeasuredRuns.LeastMs / 1000))); return; }
        long recording = Services.Recorder.SessionId;
        int number = ++_runs;
        Services.Recorder.AddRun(number, Loc.F("testrun.name", number), span.FromMs - Services.Hub.ClockOriginQpcMs, span.ToMs - Services.Hub.ClockOriginQpcMs);
        for (int i = 0; i < 20 && !Services.Run.Settled; i++) await Task.Delay(250);
        // Another recording has begun meanwhile and has emptied the meter.
        if (recording != Services.Recorder.SessionId) return;
        var stats = Services.Run.Take();
        SayRun(RunText(number, stats, _lastRun));
        if (stats.HasData) _lastRun = stats;
    }

    /// <summary>Nobody presses a key in a game that has closed. What was played until then is a run as well, and it is said how it ended.</summary>
    private void EndRunWithRecording()
    {
        if (!Services.Run.Running || Services.Run.EndWithLastFrame() is not { } span) return;
        int number = ++_runs;
        Services.Recorder.AddRun(number, Loc.F("testrun.name", number), span.FromMs - Services.Hub.ClockOriginQpcMs, span.ToMs - Services.Hub.ClockOriginQpcMs);
        SayRun(RunText(number, Services.Run.Take(), _lastRun) + "\n" + Loc.T("testrun.cut"));
    }

    internal static string RunText(int number, FrameStatistics now, FrameStatistics before)
    {
        if (!now.HasData) return Loc.F("testrun.noFrames", number);
        string N(double v) => v.ToString("0", Loc.Instance.Localizer.Culture);
        string text = Loc.F("testrun.result", number, N(now.AverageFps), N(now.Low1Fps), now.Stutters);
        return before.HasData ? text + "\n" + Loc.F("testrun.before", N(before.AverageFps), N(before.Low1Fps)) : text;
    }

    /// <summary>In the overlay when it is shown; otherwise a notification, and a sound because Windows holds those back during a game.</summary>
    private void SayRun(string text)
    {
        ShowBanner(text);
        Services.RunResult = (text, DateTime.UtcNow.AddSeconds(30));
        if (OverlayVisible) return;
        System.Media.SystemSounds.Asterisk.Play();
        Tray?.Notify(text);
    }

    public void Shutdown()
    {
        _timer.Stop();
        _awake.Dispose();
        _games?.Dispose();
        _overlay?.Close();
        Background.Stop();
        DiskSpeed.Shutdown();
        DriverDelay.Shutdown();
        Recovery.Shutdown();
        Overclock.Shutdown();
        Memory.Shutdown();
        Stress.Shutdown();
        Latency.Shutdown();
        Benchmark.Shutdown();
    }
}
