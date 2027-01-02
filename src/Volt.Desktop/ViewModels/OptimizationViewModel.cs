using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Data;
using Volt.Core.Localization;
using Volt.Desktop.Infrastructure;
using Volt.Windows.Optimization;

namespace Volt.Desktop.ViewModels;

public sealed class TweakRow : ObservableObject
{
    private readonly OptimizationViewModel _owner;
    private bool _selected;
    private TweakState _state = TweakState.Unknown;
    private string? _current;

    public TweakRow(Tweak tweak, OptimizationViewModel owner)
    {
        Tweak = tweak;
        _owner = owner;
    }

    public Tweak Tweak { get; }
    public string Title => Loc.T($"opt.{Tweak.Id}.title");
    public string Description => Loc.T($"opt.{Tweak.Id}.desc");
    public string Note => Loc.Instance.Localizer.Has($"opt.{Tweak.Id}.note") ? Loc.T($"opt.{Tweak.Id}.note") : "";
    public bool HasNote => Note.Length > 0;
    public string CategoryTitle => Loc.T("opt.cat." + Tweak.Category);
    public string RiskText => Loc.T("opt.risk." + Tweak.Risk);
    public bool IsRisky => Tweak.Risk != TweakRisk.Safe;
    /// <summary>"Can be applied" is what the button next to it says already.</summary>
    public bool ShowState => Selected || !CanSelect;
    /// <summary>Nothing to do here: in place without Volt, or not possible on this PC.</summary>
    public bool Settled => State is TweakState.Applied or TweakState.NotApplicable && !Noted;
    /// <summary>Volt has changed it. Without administrator rights it cannot be undone, and all the more it has to be seen.</summary>
    public bool Noted => TweakNotes.Noted(Tweak, _owner.Journal);
    public string StateKind => Selected ? "info" : State == TweakState.Applied ? "ok" : "none";
    public string StateShort => Selected ? Loc.T("opt.queued")
        : Blocked && State == TweakState.NotApplied ? Loc.T("opt.adminOnly") : StateText;
    public string SelectionAction => Loc.T(Selected ? "opt.remove" : "opt.select");
    public string RiskKind => Tweak.Risk == TweakRisk.Safe ? "none" : Tweak.Category == "security" ? "bad" : "warn";
    public string RiskShort => Loc.T("opt.riskShort." + Tweak.Risk);
    public string Badges => string.Join(" · ", new[]
    {
        Tweak.Recommended ? Loc.T("opt.badge.recommended") : null,
        Tweak.Retired ? Loc.T("opt.badge.retired") : null,
        Blocked ? Loc.T("opt.badge.admin") : null,
        Tweak.Effect == TweakEffect.Restart ? Loc.T("opt.badge.restart") : Tweak.Effect == TweakEffect.SignOut ? Loc.T("opt.badge.signout") : null,
    }.Where(s => s is not null));

    public TweakState State { get => _state; private set { if (Set(ref _state, value)) RaiseState(); } }
    public string StateText => State switch
    {
        TweakState.Applied => Loc.T("opt.state.applied"),
        TweakState.NotApplied => Loc.T(Tweak.Retired ? "opt.state.off" : "opt.state.notApplied"), // "available" would contradict "no longer offered"
        TweakState.NotApplicable => Loc.T("opt.state.notApplicable"),
        _ => Loc.T("opt.state.unknown"),
    };
    public string Current => _current is { Length: > 0 } c ? Loc.F("opt.current", Localize(c)) : "";
    public bool HasCurrent => Current.Length > 0;
    public bool Blocked => Tweak.NeedsAdmin && !_owner.Elevated;
    /// <summary>What is offered no longer stands here only to be undone.</summary>
    public bool CanSelect => State == TweakState.NotApplied && !Blocked && !Tweak.Retired;
    public bool Selected
    {
        get => _selected && CanSelect;
        set
        {
            if (!CanSelect || !Set(ref _selected, value)) return;
            RaiseState();
            _owner.OnSelectionChanged();
        }
    }
    /// <summary>Volt changed this setting before and remembers the previous state.</summary>
    public bool CanUndo => Noted && (!Tweak.NeedsAdmin || _owner.Elevated);
    public RelayCommand UndoCommand => new(() => _owner.Undo(this));

    private static string Localize(string current) => current switch
    {
        "auto" or "auto-delayed" or "manual" or "disabled" or "boot" or "system" => Loc.T("opt.start." + current),
        _ when current.StartsWith("half:", StringComparison.Ordinal) => Loc.T("opt.half." + current[5..]),
        _ => current,
    };

    /// <summary>Reads the state on a worker thread, then publishes it.</summary>
    public (TweakState, string?) ReadNow()
    {
        try { return (Tweak.Read(), Tweak.CurrentText()); }
        catch (Exception) { return (TweakState.Unknown, null); }
    }

    public void Publish((TweakState State, string? Current) value, bool keepSelection)
    {
        _current = value.Current;
        State = value.State;
        if (!keepSelection || !CanSelect) _selected = false;
        RaiseState();
    }

    public void RaiseState()
    {
        foreach (string p in new[] { nameof(StateText), nameof(ShowState), nameof(Badges), nameof(StateKind), nameof(StateShort), nameof(SelectionAction), nameof(Current), nameof(HasCurrent), nameof(CanSelect), nameof(Selected), nameof(CanUndo), nameof(Blocked) }) Raise(p);
    }

    public void RefreshTexts()
    {
        foreach (string p in new[] { nameof(Title), nameof(Description), nameof(Note), nameof(HasNote), nameof(CategoryTitle), nameof(RiskText), nameof(RiskShort), nameof(Badges) }) Raise(p);
        RaiseState();
    }
}

public sealed class StartupRow : ObservableObject
{
    private readonly OptimizationViewModel _owner;

    private readonly IReadOnlyList<Volt.Windows.Inventory.BootDegrader> _slow;
    /// <summary>Longest delay of the start in seconds; 0 when Windows has never blamed the program.</summary>
    public double Worst => _slow.Select(d => d.WorstSeconds).DefaultIfEmpty(0).Max();
    public int Boots => _slow.Select(d => d.Boots).DefaultIfEmpty(0).Max();
    public string Delay => Worst < 1 ? "—" : Loc.F("boot.delay", Worst.ToString("0", Loc.Instance.Localizer.Culture), _slow.Max(d => d.Boots));

    /// <summary>Processor time and data after signing in; null when Windows has not seen it start.</summary>
    private readonly (double CpuSeconds, double Megabytes)? _cost;
    public double Seconds => _cost?.CpuSeconds ?? -1;
    /// <summary>What was measured and is tiny is not shown as nothing.</summary>
    public string Work => _cost is not { } c ? "—" : Loc.F("boot.work", Math.Max(0.1, c.CpuSeconds).ToString("0.0", Loc.Instance.Localizer.Culture), Math.Max(1, c.Megabytes).ToString("0", Loc.Instance.Localizer.Culture));

    public StartupRow(StartupItem item, OptimizationViewModel owner, IReadOnlyList<Volt.Windows.Inventory.BootDegrader> slow, (double CpuSeconds, double Megabytes)? cost)
    {
        _slow = slow;
        _cost = cost;
        Item = item;
        _owner = owner;
    }

    public string? WhyNot => CanChange ? null : Loc.T("opt.adminOnly");
    public void RefreshTexts() => RaiseAll();
    public StartupItem Item { get; }
    public string Name => Item.DisplayName;
    public string Publisher => Item.Publisher.Length > 0 ? Item.Publisher : Item.Through.Length > 0 ? Loc.F("opt.startup.through", Item.Through) : "—";
    public string Location => Item.Location;
    public string Command => Item.Command;
    public bool CanChange => !Item.MachineWide || _owner.Elevated;
    public bool Enabled
    {
        get => Item.Enabled;
        set
        {
            if (value == Item.Enabled || !CanChange) return;
            try
            {
                StartupManager.SetEnabled(Item, value);
                _owner.StartupChanged();
            }
            catch (Exception ex)
            {
                _owner.Main.ShowBanner(Loc.F("opt.failed", ex.Message), error: true);
            }
            RaiseAll();
        }
    }
}

/// <summary>
/// System optimisation: reversible settings, services, startup programs, page file and maintenance. Nothing is
/// changed without the user selecting it and confirming; every change is journaled with the previous state.
/// </summary>
public sealed class OptimizationViewModel : PageViewModel
{
    private bool _busy, _loaded, _createRestorePoint = true;
    private string _status = "", _pageFileText = "", _pageFileRecommendation = "", _maintenanceStatus = "", _startupSummary = "";
    private PageFileState? _pageFile;
    private int _pageFileMode;
    private string _pageFileDrive = "C:";
    private int _customInitial = 4096, _customMaximum = 8192;
    private (int Initial, int Maximum) _recommended;

    public OptimizationViewModel(MainViewModel main) : base(main)
    {
        Journal = new OptimizationJournal(Path.Combine(Services.DataDirectory, "optimization-journal.json"));
        // Settings that need the most care come last.
        foreach (var t in TweakCatalog.Create().Where(t => !t.Retired || TweakNotes.Noted(t, Journal)).OrderBy(t => t.Category switch { "services" => 1, "security" => 2, _ => 0 })) Rows.Add(new TweakRow(t, this));
        RowsView = CollectionViewSource.GetDefaultView(Rows);
        RowsView.Filter = o => ShowSettled || o is TweakRow { Settled: false };
        RowsView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(TweakRow.CategoryTitle)));
        ApplyCommand = new RelayCommand(() => _ = ApplyAsync(Rows), () => !Busy && Rows.Any(r => r.Selected));
        UndoAllCommand = new RelayCommand(() => _ = UndoAllAsync(), () => !Busy && Journal.Entries.Count > 0);
        RefreshCommand = new RelayCommand(() => _ = LoadAsync(), () => !Busy);
        RestartAdminCommand = new RelayCommand(() => Main.Overview.RestartElevatedCommand.Execute(null), () => !Elevated);
        ApplyPageFileCommand = new RelayCommand(() => _ = ApplyPageFileAsync(), () => !Busy && Elevated && _pageFile is not null);
        UndoPageFileCommand = new RelayCommand(() => _ = UndoPageFileAsync(), () => !Busy && Elevated && Journal.Find("pagefile") is not null);
        RestorePointCommand = new RelayCommand(() => _ = RunMaintenance(() => Maintenance.CreateRestorePoint(Loc.T("opt.restorePointName"), out string m) ? Loc.T("opt.restorePoint.ok") : Loc.F("opt.restorePoint.failed", m)), () => !Busy && Elevated);
        ComponentCleanupCommand = new RelayCommand(() => _ = RunMaintenance(() => Loc.F("opt.dism.done", Maintenance.ComponentCleanup())), () => !Busy && Elevated);
        FlushDnsCommand = new RelayCommand(() => _ = RunMaintenance(() => Maintenance.FlushDns()), () => !Busy);
        RestartExplorerCommand = new RelayCommand(() => _ = RunMaintenance(() => { Maintenance.RestartExplorer(); return Loc.T("opt.explorer.done"); }), () => !Busy);
    }

    /// <summary>Tabs of OptimizationView.</summary>
    public const int StartupTab = 1, PageFileTab = 2;
    private int _selectedTab;
    public int SelectedTab { get => _selectedTab; set => Set(ref _selectedTab, value); }
    public OptimizationJournal Journal { get; }
    public bool Elevated => Services.Elevated;
    public bool NotElevated => !Elevated;
    public ObservableCollection<TweakRow> Rows { get; } = [];
    public ICollectionView RowsView { get; }
    private bool _showSettled;
    public bool ShowSettled { get => _showSettled; set { if (Set(ref _showSettled, value)) RowsView.Refresh(); } }
    public string SettledText => Loc.F("opt.showSettled", Rows.Count(r => r.Settled));
    private void ShowRows() { RowsView.Refresh(); Raise(nameof(SettledText)); }
    public ObservableCollection<StartupRow> StartupRows { get; } = [];
    public RelayCommand ApplyCommand { get; }
    public RelayCommand UndoAllCommand { get; }
    public RelayCommand RefreshCommand { get; }
    public RelayCommand RestartAdminCommand { get; }
    public RelayCommand ApplyPageFileCommand { get; }
    public RelayCommand UndoPageFileCommand { get; }
    public RelayCommand RestorePointCommand { get; }
    public RelayCommand ComponentCleanupCommand { get; }
    public RelayCommand FlushDnsCommand { get; }
    public RelayCommand RestartExplorerCommand { get; }

    public bool Busy
    {
        get => _busy;
        private set
        {
            if (!Set(ref _busy, value)) return;
            Raise(nameof(Idle));
            // Windows asks the buttons only after a click or a key, and the work may have taken minutes.
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }
    public bool Idle => !Busy;
    public string Status { get => _status; private set => Set(ref _status, value); }
    public bool CreateRestorePoint { get => _createRestorePoint && Elevated; set => Set(ref _createRestorePoint, value); }
    public string ApplyText => Rows.Count(r => r.Selected) is > 0 and var n ? Loc.F("opt.applyCount", n) : Loc.T("opt.apply");
    public string StartupSummary { get => _startupSummary; private set => Set(ref _startupSummary, value); }

    public string PageFileText { get => _pageFileText; private set => Set(ref _pageFileText, value); }
    public string PageFileRecommendation { get => _pageFileRecommendation; private set => Set(ref _pageFileRecommendation, value); }
    /// <summary>0 = system managed (all drives), 1 = recommended fixed size, 2 = custom size.</summary>
    public int PageFileMode { get => _pageFileMode; set { if (Set(ref _pageFileMode, value)) Raise(nameof(IsCustom)); } }
    public bool IsCustom => PageFileMode == 2;
    public System.Collections.ObjectModel.ObservableCollection<string> Drives { get; } = [Volt.Desktop.Services.LocalDrives.System.TrimEnd('\\')];
    private async Task ListDrivesAsync()
    {
        await Volt.Desktop.Services.LocalDrives.FillAsync(Drives, removable: false, d => d.TrimEnd('\\'));
        Raise(nameof(PageFileDrive)); // it may be one of those that have just been added
    }
    /// <summary>A list that does not hold the drive yet has nothing chosen; that is no choice of the user.</summary>
    public string PageFileDrive { get => _pageFileDrive; set { if (value is not null) Set(ref _pageFileDrive, value); } }
    public int CustomInitial { get => _customInitial; set => Set(ref _customInitial, Math.Max(0, value)); }
    public int CustomMaximum { get => _customMaximum; set => Set(ref _customMaximum, Math.Max(0, value)); }
    public string MaintenanceStatus { get => _maintenanceStatus; private set => Set(ref _maintenanceStatus, value); }

    public void OnSelectionChanged()
    {
        Raise(nameof(ApplyText));
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    public override void OnShown()
    {
        _ = ListDrivesAsync();
        if (!_loaded && !Busy) _ = LoadAsync();
    }

    private async Task LoadAsync(bool keepSelection = false)
    {
        Busy = true;
        Status = Loc.T("opt.reading");
        try
        {
            var all = Rows.ToList();
            var states = await Task.Run(() => all.Select(r => r.ReadNow()).ToList());
            for (int i = 0; i < all.Count; i++) all[i].Publish(states[i], keepSelection);
            ShowRows();
            await LoadStartupAsync();
            await LoadPageFileAsync();
            _loaded = true;
            Status = "";
        }
        catch (Exception ex)
        {
            Status = Loc.F("opt.failed", ex.Message);
        }
        finally
        {
            Busy = false;
            OnSelectionChanged();
        }
    }

    private async Task LoadStartupAsync()
    {
        var (items, boot, shutdown, starts) = await Task.Run(() => (StartupManager.Read(), Volt.Windows.Inventory.BootPerformance.Read(), Volt.Windows.Inventory.ShutdownPerformance.Read(), Volt.Windows.Inventory.StartupCost.Read()));
        _shutdown = shutdown;
        StartupRows.Clear();
        // What slows the start comes first, then what starts at all.
        foreach (var row in items.Select(i => new StartupRow(i, this, boot?.Degraders.Where(d => i.Starts(d.Path)).ToList() ?? [], Volt.Windows.Inventory.StartupCost.Of(starts, i.Starts)))
                     .OrderByDescending(r => r.Enabled).ThenByDescending(r => r.Worst).ThenByDescending(r => r.Seconds)) StartupRows.Add(row);
        _boot = boot;
        foreach (string p in new[] { nameof(BootTitle), nameof(BootText), nameof(FirmwareText), nameof(ShutdownText) }) Raise(p);
        StartupChanged();
    }

    /// <summary>Many small programs that Windows blames for nothing, for design checks.</summary>
    public void ShowStartExample()
    {
        StartupRows.Clear();
        foreach (var (name, maker, cpu, mb) in new[] { ("Example Chat", "Example Inc.", 6.4, 210.0), ("Example Launcher", "Example Games", 5.1, 340), ("Example Cloud", "Example Inc.", 4.2, 95), ("Example Music", "Example Sound", 3.7, 120), ("Example Update", "Example Inc.", 2.9, 40), ("Example Mouse", "Example Devices", 2.2, 30) })
            StartupRows.Add(new(new StartupItem { Name = name, Command = $@"C:\Example\{name}.exe", Location = "HKCU Run", Publisher = maker, Enabled = true }, this, [], (cpu, mb)));
        _boot = ([.. Enumerable.Range(0, 5).Select(i => new Volt.Windows.Inventory.BootRecord(DateTime.UtcNow.AddDays(-i), 58, 11, 47))], []);
        foreach (string p in new[] { nameof(BootTitle), nameof(FirmwareText), nameof(ShutdownText) }) Raise(p);
        StartupChanged();
    }

    private (List<Volt.Windows.Inventory.BootRecord> Boots, List<Volt.Windows.Inventory.BootDegrader> Degraders)? _boot;
    private List<Volt.Windows.Inventory.BootRecord> LastBoots => _boot?.Boots.Where(b => double.IsFinite(b.MainPathSeconds) && double.IsFinite(b.PostBootSeconds)).Take(5).ToList() ?? [];
    private static double Median(IEnumerable<double> values) { var s = values.Order().ToArray(); return s[s.Length / 2]; }
    /// <summary>How long the PC takes to start, as Windows measured it.</summary>
    public string BootTitle => _boot is null ? Loc.T(_loaded || Elevated ? "boot.noData" : "boot.needsAdmin") : LastBoots is not { Count: > 0 } b ? Loc.T("boot.noData")
        : Loc.F("boot.title", Median(b.Select(x => x.MainPathSeconds)).ToString("0", Loc.Instance.Localizer.Culture), Median(b.Select(x => x.PostBootSeconds)).ToString("0", Loc.Instance.Localizer.Culture));
    private Volt.Windows.Inventory.ShutdownReport? _shutdown;
    /// <summary>The other end of the day. Who holds it up is worth a word only when it is slow.</summary>
    public string ShutdownText => _shutdown is not { Measured: > 0 } s ? "" : Loc.F(s.Slow && s.Culprits.Count > 0 ? "boot.shutdown.by" : "boot.shutdown", s.Seconds.ToString("0", Loc.Instance.Localizer.Culture), string.Join(", ", s.Culprits));
    /// <summary>The part before Windows, which no list of programs explains.</summary>
    public string FirmwareText => Volt.Windows.Inventory.BootPerformance.FirmwareSeconds() is { } s
        ? Loc.F(s >= Volt.Windows.Inventory.BootPerformance.SlowFirmware ? "boot.firmware.slow" : "boot.firmware.fine", s.ToString("0", Loc.Instance.Localizer.Culture)) : "";
    /// <summary>"Another 90 s, and none of these programs is to blame" left everybody wondering who it is then.</summary>
    internal static string BootSentence(Volt.Windows.Inventory.StartVerdict v)
    {
        string names = string.Join(", ", v.Names);
        return v.Key switch
        {
            "programs" => Loc.F("boot.slow", names),
            "many" => Loc.F("boot.many", v.Count, v.Seconds.ToString("0", Loc.Instance.Localizer.Culture), names),
            "others" => Loc.F("boot.others", names),
            "drive" => Loc.T("boot.drive") + (names.Length > 0 ? " " + Loc.F("boot.drive.also", names) : ""),
            _ => Loc.T("boot.fine"),
        };
    }
    /// <summary>Blamed by Windows and in no line of the list, neither turned on nor off.</summary>
    internal static List<string> Outside(IEnumerable<Volt.Windows.Inventory.BootDegrader> blamed, IReadOnlyList<(string Name, string Command)> list) =>
        blamed.Where(d => d.Matters && !Volt.Windows.Inventory.StartCause.OnlyWaits(d) && !list.Any(r => d.BelongsTo(r.Name, r.Command))).Take(3).Select(d => d.Name).ToList();
    public string BootText
    {
        get
        {
            if (LastBoots is not { Count: > 0 } b) return "";
            var on = StartupRows.Where(r => r.Enabled).Select(r => new Volt.Windows.Inventory.StartProgram(r.Name, r.Seconds, r.Worst, r.Boots)).ToList();
            string date = b[0].TimeUtc.ToLocalTime().ToString("d", Loc.Instance.Localizer.Culture);
            var verdict = Volt.Windows.Inventory.StartCause.Of(Median(b.Select(x => x.MainPathSeconds)), Median(b.Select(x => x.PostBootSeconds)), on,
                Outside(_boot?.Degraders ?? [], StartupRows.Select(r => (r.Name, r.Item.Launch)).ToList()));
            return BootSentence(verdict) + " " + Loc.F("boot.measured", b.Count, date);
        }
    }

    public void StartupChanged()
    {
        Raise(nameof(BootText));
        UpdateStartupSummary();
    }

    private void UpdateStartupSummary() => StartupSummary = Loc.F("opt.startup.summary", StartupRows.Count(r => r.Enabled), StartupRows.Count);

    private async Task LoadPageFileAsync()
    {
        try
        {
            _pageFile = await Task.Run(PageFile.Read);
            double recorded = Services.Database.MaxValue("memory/commit/used");
            double peak = await Task.Run(() => Volt.Windows.Crashes.MemoryShortages.MostPromisedMB(recorded, Volt.Windows.Crashes.MemoryShortages.MostSinceStart(),
                Volt.Windows.Crashes.MemoryShortages.Report(Volt.Windows.Crashes.MemoryShortages.Read(), DateTime.UtcNow, 0)));
            _recommended = PageFile.Recommend(_pageFile.RamMB, peak);
            var c = Loc.Instance.Localizer.Culture;
            string Gb(double mb) => (mb / 1024).ToString("0.#", c) + " " + Volt.Core.Localization.ValueFormatter.Unit("GB", c);
            string settings = _pageFile.AutomaticAllDrives ? Loc.T("opt.pf.auto")
                : _pageFile.Settings.Count == 0 ? Loc.T("opt.pf.none")
                : string.Join("; ", _pageFile.Settings.Select(s => s.SystemManaged ? Loc.F("opt.pf.systemSize", s.Path) : Loc.F("opt.pf.fixed", s.Path, Gb(s.InitialMB), Gb(s.MaximumMB))));
            string usage = string.Join("; ", _pageFile.Usage.Select(u => Loc.F("opt.pf.usage", u.Path, Gb(u.AllocatedMB), Gb(u.CurrentMB), Gb(u.PeakMB))));
            PageFileText = Loc.F("opt.pf.current", settings, Gb(_pageFile.RamMB)) + (usage.Length > 0 ? "\n" + usage : "");
            PageFileRecommendation = Loc.F("opt.pf.recommend", Gb(_recommended.Initial), Gb(_recommended.Maximum),
                double.IsNaN(peak) ? Loc.T("opt.pf.noPeak") : Loc.F("opt.pf.peak", Gb(peak)));
            if (_pageFile.Settings.FirstOrDefault() is { } first && first.Path.Length >= 2) PageFileDrive = first.Path[..2].ToUpperInvariant();
            CustomInitial = _recommended.Initial;
            CustomMaximum = _recommended.Maximum;
        }
        catch (Exception ex)
        {
            PageFileText = Loc.F("opt.failed", ex.Message);
        }
    }

    /// <summary>Applies one setting from another page, with the same confirmation and undo journal, without a restore point.</summary>
    public async Task ApplyOneAsync(string id)
    {
        var row = Rows.First(r => r.Tweak.Id == id);
        row.Publish(await Task.Run(row.ReadNow), keepSelection: true);
        ShowRows();
        if (!row.CanSelect || Busy) return;
        bool restorePoint = _createRestorePoint;
        _createRestorePoint = false;
        try { await ApplyChosenAsync([row]); }
        finally { _createRestorePoint = restorePoint; }
    }

    private Task ApplyAsync(IEnumerable<TweakRow> source) => ApplyChosenAsync(source.Where(r => r.Selected).ToList());

    private async Task ApplyChosenAsync(List<TweakRow> chosen)
    {
        if (chosen.Count == 0) return;
        string list = string.Join("\n", chosen.Select(r => "• " + r.Title + (r.IsRisky ? $" ({r.RiskText})" : "")));
        bool restart = chosen.Any(r => r.Tweak.Effect == TweakEffect.Restart);
        if (MessageBox.Show(Loc.F("opt.confirm", list) + (restart ? "\n\n" + Loc.T("opt.confirmRestart") : ""), "Volt",
                MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        Busy = true;
        try
        {
            if (CreateRestorePoint)
            {
                Status = Loc.T("opt.restorePoint.creating");
                string name = Loc.T("opt.restorePointName");
                bool ok = await Task.Run(() => Maintenance.CreateRestorePoint(name, out _));
                if (!ok && MessageBox.Show(Loc.T("opt.restorePoint.continue"), "Volt", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            }
            int done = 0;
            var errors = new List<string>();
            foreach (var row in chosen)
            {
                Status = Loc.F("opt.applying", row.Title);
                try
                {
                    await Task.Run(() => TweakNotes.Apply(row.Tweak, Journal));
                    done++;
                }
                catch (Volt.Windows.Optimization.TamperProtectionException)
                {
                    // Nothing was changed. Only the user can switch Tamper Protection off, in Windows Security.
                    errors.Add($"{row.Title}: {Loc.T("opt.tamper")}");
                    try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("windowsdefender://threatsettings") { UseShellExecute = true }); } catch (Exception) { }
                }
                catch (Exception ex)
                {
                    errors.Add($"{row.Title}: {ex.Message}");
                }
            }
            Status = Loc.F("opt.applied", done) + (errors.Count > 0 ? " " + Loc.F("opt.errors", string.Join("; ", errors)) : "")
                     + (restart && done > 0 ? " " + Loc.T("opt.needRestart") : "");
        }
        finally
        {
            Busy = false;
        }
        string status = Status;
        await LoadAsync(keepSelection: true);
        Status = status;
    }

    public void Undo(TweakRow row) => _ = UndoAsync([row]);

    /// <summary>What is not offered any more goes as soon as it is undone, and not only at the next start.</summary>
    internal void LeaveOut() { foreach (var row in Rows.Where(r => r.Tweak.Retired && !r.Noted).ToList()) Rows.Remove(row); }

    private async Task UndoAllAsync()
    {
        if (MessageBox.Show(Loc.F("opt.undoAllConfirm", Journal.Entries.Count), "Volt", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        var rows = Rows.Where(r => r.Noted).ToList();
        await UndoAsync(rows);
        if (Journal.Find("pagefile") is null) return;
        string settings = rows.Count > 0 ? Status + " " : "";
        await UndoPageFileAsync();
        Status = settings + Status; // what could not be undone must not vanish behind the page file
    }

    private async Task UndoAsync(List<TweakRow> rows)
    {
        Busy = true;
        int done = 0;
        var errors = new List<string>();
        try
        {
            foreach (var row in rows)
            {
                if (!row.Noted) continue;
                try
                {
                    await Task.Run(() => TweakNotes.Undo(row.Tweak, Journal));
                    done++;
                }
                catch (Exception ex)
                {
                    errors.Add($"{row.Title}: {ex.Message}");
                }
            }
            LeaveOut();
            Status = Loc.F("opt.undone", done) + (errors.Count > 0 ? " " + Loc.F("opt.errors", string.Join("; ", errors)) : "");
        }
        finally
        {
            Busy = false;
        }
        string status = Status;
        await LoadAsync(keepSelection: true);
        Status = status;
    }

    private async Task ApplyPageFileAsync()
    {
        string drive = PageFileDrive;
        var (initial, maximum) = PageFileMode switch { 1 => _recommended, 2 => (CustomInitial, CustomMaximum), _ => (0, 0) };
        if (PageFileMode == 2 && (maximum < initial || initial < 0)) { Status = Loc.T("opt.pf.invalid"); return; }
        string tight = "";
        if (PageFileMode != 0 && _pageFile is { } present)
        {
            int room;
            try { room = PageFile.RoomMB(present, drive, new DriveInfo(drive + "\\").TotalFreeSpace); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { Status = Loc.F("opt.failed", ex.Message); return; }
            string gb = (room / 1024.0).ToString("0.#", Loc.Instance.Localizer.Culture) + " " + Volt.Core.Localization.ValueFormatter.Unit("GB", Loc.Instance.Localizer.Culture);
            if (PageFile.Fit(initial, maximum, room) is not { } fits) { Status = Loc.F("opt.pf.noRoom", drive, gb); return; }
            if (fits.MaximumMB < maximum) tight = "\n\n" + Loc.F("opt.pf.tight", drive, gb);
            maximum = fits.MaximumMB;
        }
        string what = (PageFileMode == 0 ? Loc.T("opt.pf.auto") : Loc.F("opt.pf.fixed", drive, $"{initial} {Volt.Core.Localization.ValueFormatter.Unit("MB", Loc.Instance.Localizer.Culture)}", $"{maximum} {Volt.Core.Localization.ValueFormatter.Unit("MB", Loc.Instance.Localizer.Culture)}")) + tight;
        if (MessageBox.Show(Loc.F("opt.pf.confirm", what), "Volt", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        Busy = true;
        try
        {
            await Task.Run(() =>
            {
                bool first = Journal.Find("pagefile") is null;
                Journal.Record("pagefile", PageFile.Capture());
                try
                {
                    if (PageFileMode == 0) PageFile.SetAutomatic();
                    else PageFile.SetSingle(drive, initial, maximum);
                }
                // Nothing was changed, so there is nothing to undo either.
                catch (PageFileRefusedException ex) when (ex.Unchanged && first) { Journal.Remove("pagefile"); throw; }
            });
            Status = Loc.T("opt.pf.done");
        }
        catch (PageFileRefusedException ex) { Status = Refused(ex); }
        catch (Exception ex)
        {
            Status = Loc.F("opt.failed", ex.Message);
        }
        finally
        {
            Busy = false;
        }
        await LoadPageFileAsync();
    }

    internal static string Refused(PageFileRefusedException ex) => Loc.F(ex.Unchanged ? "opt.pf.refused" : "opt.pf.refusedHalf", ex.Message.TrimEnd('.'));

    private async Task UndoPageFileAsync()
    {
        var entry = Journal.Find("pagefile");
        if (entry is null) return;
        Busy = true;
        try
        {
            await Task.Run(() => PageFile.Restore(entry.Backup));
            Journal.Remove("pagefile");
            Status = Loc.T("opt.pf.undone");
        }
        catch (PageFileRefusedException ex) { Status = Refused(ex); }
        catch (Exception ex)
        {
            Status = Loc.F("opt.failed", ex.Message);
        }
        finally
        {
            Busy = false;
        }
        await LoadPageFileAsync();
    }

    private async Task RunMaintenance(Func<string> action)
    {
        Busy = true;
        MaintenanceStatus = Loc.T("opt.working");
        try { MaintenanceStatus = await Task.Run(action); }
        catch (Exception ex) { MaintenanceStatus = Loc.F("opt.failed", ex.Message); }
        finally { Busy = false; }
    }

    public override void OnLanguageChanged()
    {
        foreach (var r in Rows) r.RefreshTexts();
        Raise(nameof(SettledText));
        foreach (var row in StartupRows) row.RefreshTexts();
        RowsView.Refresh();
        if (_loaded) { _ = LoadPageFileAsync(); StartupChanged(); }
        OnSelectionChanged();
        base.OnLanguageChanged();
    }
}
