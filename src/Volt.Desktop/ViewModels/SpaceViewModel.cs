using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Volt.Core.Localization;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.Services;
using Volt.Windows.Inventory;
using Volt.Windows.Optimization;
using Volt.Windows.Space;

namespace Volt.Desktop.ViewModels;

public sealed record TargetDrive(string Root, long Free, bool Rotational)
{
    public override string ToString() => Loc.F(Rotational ? "space.target.hdd" : "space.target.ssd", Root.TrimEnd('\\'), ValueFormatter.Bytes(Free, Loc.Instance.Localizer.Culture));
}

/// <param name="MostMB">The most memory programs have asked for.</param>
/// <param name="EnoughMB">A page file of this size would do.</param>
internal sealed record PageFileAdvice(string Kind, double MostMB, int EnoughMB, int Shortages, string Grown);

/// <summary>One recommendation of the disk space helper with its action.</summary>
public sealed class SpaceAdvice(SpaceFinding finding, SpaceViewModel owner) : ObservableObject
{
    private TargetDrive? _target;
    public SpaceFinding Finding => finding;
    private static string Bytes(long b) => ValueFormatter.Bytes(b, Loc.Instance.Localizer.Culture);
    public string Title => finding.Name.Length > 0 ? Loc.F($"space.kind.{finding.Kind}", finding.Name) : Loc.T($"space.kind.{finding.Kind}");
    public string Size => Bytes(finding.Bytes);
    public string Location => finding.Path;
    public double Share => owner.UsedBytes > 0 ? 100d * finding.Bytes / owner.UsedBytes : 0;
    public string Glyph => finding.Kind switch
    {
        "models" => "\uE99A", "docker" or "wsl" => "\uE7B8", "steam" or "leftgame" => "\uE7FC", "cleanup" => "\uE74D", "phone" => "\uE8EA", "oldwindows" or "setup" => "\uE770", "restore" => "\uE81C", "downloads" => "\uE896", "cache" => "\uE943", "hibernation" => "\uE708", _ => "\uE964",
    };

    /// <summary>Whether it may go, in one word: ok, shrink, move, look or keep.</summary>
    /// <param name="battery">Hibernation saves open work when it runs empty.</param>
    internal static string VerdictOf(string kind, string? page, bool battery = false) => kind switch
    {
        "cleanup" => "ok",
        "hibernation" => battery ? "look" : "ok",
        "docker" or "wsl" => "shrink",
        "pagefile" => page == "spare" ? "shrink" : "keep",
        "models" or "phone" or "steam" => "move",
        _ => "look",
    };
    private string Verdict => VerdictOf(finding.Kind, owner.PageAdvice?.Kind, owner.HasBattery);
    internal static string HibernationText(bool battery, bool elevated) => Loc.T(battery ? "space.text.hibernation.battery" : "space.text.hibernation") + (elevated ? "" : " " + Loc.T("space.needsAdmin"));
    public string VerdictText => Loc.T("space.verdict." + Verdict);
    public string VerdictKind => Verdict switch { "ok" => "ok", "look" => "warn", "keep" => "none", _ => "info" };
    /// <summary>What may go stands first; what should stay stands last.</summary>
    internal int Rank => (finding.Kind == "cleanup" ? -1 : 0) + Array.IndexOf(["ok", "shrink", "move", "look", "keep"], Verdict);
    public bool HasMap => finding.Path.Length > 0;

    public string Text => finding.Kind switch
    {
        "cleanup" when finding.Reclaimable is > 0 and var bin => Loc.T("space.text.cleanup") + " " + Loc.F("space.text.cleanup.bin", Bytes(bin)),
        "oldwindows" or "setup" when !owner.Elevated => Loc.T("space.text." + finding.Kind) + " " + Loc.T("space.text.partly"),
        "docker" when finding.Reclaimable is > 0 and var cache => Loc.F("space.text.docker.cache", Bytes(cache)),
        "docker" => Loc.T(VirtualDisk.DockerRunning() ? "space.text.docker.running" : "space.text.docker"),
        "pagefile" when owner.PageAdvice is { Kind: "short" } a => Loc.F("space.text.pagefile.short", a.Shortages) + a.Grown,
        "pagefile" when owner.PageAdvice is { } a && double.IsFinite(a.MostMB) => Loc.F("space.text.pagefile." + a.Kind, Bytes((long)a.MostMB << 20), Bytes((long)a.EnoughMB << 20)) + a.Grown,
        "models" or "phone" when finding.Obstacle.Length > 0 => Loc.T("space.error." + finding.Obstacle).TrimEnd(':', '.') + "." + (finding.Name == "Hugging Face" ? " " + Loc.T("space.text.models.hf") : ""),
        "cache" => Loc.T(finding.Command.Length > 0 ? "space.text.cache" : "space.text.cache.manual"),
        "hibernation" => HibernationText(owner.HasBattery, owner.Elevated),
        _ => Loc.T($"space.text.{finding.Kind}"),
    };

    public bool CanMove => finding.Kind is "models" or "phone" && finding.Obstacle.Length == 0 && Targets.Count > 0;
    public bool NoTarget => finding.Kind is "models" or "phone" && finding.Obstacle.Length == 0 && Targets.Count == 0;
    public string NoTargetText => Loc.F("space.noTarget", Bytes(finding.Bytes));
    /// <summary>Drives with enough room for this folder.</summary>
    public IReadOnlyList<TargetDrive> Targets => field ??= owner.Drives.Where(d => d.Free >= finding.Bytes + FolderMover.Reserve).ToList();
    public TargetDrive? Target { get => _target ??= Targets.FirstOrDefault(); set => Set(ref _target, value); }

    public string Command => finding.Command;
    /// <summary>The main action; "" when there is only advice.</summary>
    public string Action => finding.Kind switch
    {
        "models" or "phone" => CanMove ? "move" : "",
        "cleanup" => "clean",
        "oldwindows" or "setup" => "storage",
        "restore" => "protection",
        "leftgame" or "downloads" => "open",
        "docker" when finding.Reclaimable is >= 1L << 30 => "dockercache",
        "docker" => VirtualDisk.DockerRunning() ? "" : "compact",
        "wsl" => "compact",
        "hibernation" => owner.Elevated ? "hibernation" : "",
        "pagefile" when owner.PageAdvice is { Kind: "spare" } => "pagefile",
        "cache" when finding.Command.Length > 0 => "copy",
        _ => "",
    };
    public bool HasAction => Action.Length > 0;
    public string ActionText => HasAction ? Loc.T("space.do." + Action) : "";
}

public sealed class MovedRow(MovedFolder moved) : SpokenItem
{
    public MovedFolder Moved => moved;
    public string Text => Loc.F("space.moved.row", moved.Source, moved.Target);
}

/// <summary>Disk space: the helper recognises large residents of the system drive; the map shows every folder.</summary>
public sealed class SpaceViewModel : PageViewModel
{
    private bool _busy, _loaded;
    private int _tab;
    private string _status = "", _phase = "";
    private double _progress = double.NaN;
    private long _free, _used, _total;
    private CancellationTokenSource? _work;

    public HoldersPanel Holders { get; }

    public SpaceViewModel(MainViewModel main) : base(main)
    {
        Holders = new HoldersPanel(() => Elevated);
        RefreshCommand = new RelayCommand(() => _ = LoadAsync(), () => !Busy);
        CancelCommand = new RelayCommand(() => _work?.Cancel(), () => _work is not null);
        ActCommand = new RelayCommand(p => { if (p is SpaceAdvice a) _ = ActAsync(a); }, _ => !Busy);
        MapCommand = new RelayCommand(p =>
        {
            if (p is not SpaceAdvice a) return;
            Tab = MapTab;
            Map.ScanPath(Directory.Exists(a.Finding.Path) ? a.Finding.Path : Path.GetDirectoryName(a.Finding.Path)!);
        }, _ => !Map.Busy);
        RestoreCommand = new RelayCommand(p => { if (p is MovedRow r) _ = RestoreAsync(r.Moved); }, _ => !Busy);
        Map.History = new Volt.Windows.Space.SpaceHistory(System.IO.Path.Combine(Services.DataDirectory, "space"));
    }

    public SpaceMapPanel Map { get; } = new();
    public ObservableCollection<SpaceAdvice> Advice { get; } = [];
    /// <summary>Package caches of developers: many small ones, shown as one card.</summary>
    public ObservableCollection<SpaceAdvice> Caches { get; } = [];
    public bool HasCaches => Caches.Count > 0;
    /// <summary>pnpm shares its files with the projects and can only drop what none of them uses.</summary>
    public bool HasPnpm => Caches.Any(c => c.Finding.Name == "pnpm");
    public string CachesSummary => Loc.F("space.caches", ValueFormatter.Bytes(Caches.Sum(c => c.Finding.Bytes), Loc.Instance.Localizer.Culture), string.Join(", ", Caches.Select(c => c.Finding.Name)));
    public ObservableCollection<MovedRow> Moved { get; } = [];
    public bool HasMoved => Moved.Count > 0;

    // ---- folders moved by older versions, which did not take their permissions along ----
    private List<MovedFolder> _open = [];
    public bool HasOpen => _open.Count > 0;
    public string OpenText => HasOpen ? Loc.F("space.open.text", string.Join("\n", _open.Select(m => "• " + m.Target))) : "";
    public RelayCommand CloseOpenCommand => new(() => _ = CloseOpenAsync(), () => !Busy);
    public RelayCommand LeaveOpenCommand => new(() => Decided(_open), () => !Busy);

    internal static List<MovedFolder> OpenOnes(IEnumerable<MovedFolder> moved) => [.. moved.Where(m => !m.AccessKnown && FolderMover.LeadsTo(m.Source, m.Target) && FileExtras.OpenToOthers(m.Source, m.Target))];

    /// <summary>At the start, once: how many there are. Only looks; what happens is decided on the page.</summary>
    public int OpenToTell()
    {
        if (Services.Settings.MovedAccessTold || Services.Settings.MovedFolders.Count == 0) return 0;
        int open = OpenOnes(Services.Settings.MovedFolders.ToList()).Count;
        if (open > 0) { Services.Settings.MovedAccessTold = true; Services.Settings.Save(); }
        return open;
    }

    private void Decided(IEnumerable<MovedFolder> which)
    {
        foreach (var m in which.ToList()) m.AccessKnown = true;
        Services.Settings.Save();
        ShowOpen([.. _open.Where(m => !m.AccessKnown)]);
    }

    private void ShowOpen(List<MovedFolder> open)
    {
        _open = open;
        foreach (string p in new[] { nameof(HasOpen), nameof(OpenText) }) Raise(p);
    }

    private Task CloseOpenAsync()
    {
        var which = _open.ToList();
        return RunAsync(Loc.T("space.open.confirm"), _ =>
        {
            foreach (var m in which)
            {
                FileExtras.CloseToOthers(m.Source, m.Target);
                m.AccessKnown = true;
                Services.Settings.Save();
            }
            return Loc.T("space.open.done");
        });
    }

    /// <summary>A moved copy of a phone that others can read, for design checks.</summary>
    public void ShowOpenExample() => ShowOpen([new() { Source = @"C:\Users\Example\Apple\MobileSync\Backup", Target = @"D:\VoltMoved\iPhone-Backup" }]);
    public RelayCommand RefreshCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand ActCommand { get; }
    public RelayCommand MapCommand { get; }
    public RelayCommand RestoreCommand { get; }

    public const int CleanupTab = 1, MapTab = 2;
    /// <summary>0 = helper, 1 = cleanup, 2 = folder map.</summary>
    public int Tab { get => _tab; set { if (Set(ref _tab, value) && value == CleanupTab) Cleanup.OnShown(); } }
    public CleanerViewModel Cleanup => Main.Cleaner;
    public bool Elevated => Services.Elevated;
    internal bool HasBattery { get; } = InventoryService.HasBattery();
    public bool Busy { get => _busy; private set { if (Set(ref _busy, value)) CommandManager.InvalidateRequerySuggested(); } }
    public bool Working => _work is not null;
    public bool NothingFound => _loaded && !Busy && Advice.Count == 0 && Caches.Count == 0;
    public string Status { get => _status; private set => Set(ref _status, value); }
    public string Phase { get => _phase; private set => Set(ref _phase, value); }
    public double Progress { get => _progress; private set { if (Set(ref _progress, value)) Raise(nameof(Indeterminate)); } }
    public bool Indeterminate => double.IsNaN(_progress);

    public IReadOnlyList<TargetDrive> Drives { get; private set; } = [];
    internal PageFileAdvice? PageAdvice { get; private set; }
    public long UsedBytes => _used;
    public RelayCommand RestartAdminCommand => Main.Overview.RestartElevatedCommand;
    public string DriveName => Path.GetPathRoot(Environment.SystemDirectory)!.TrimEnd('\\');
    public double UsedPercent => _total > 0 ? 100d * _used / _total : 0;
    public string FreeText => _total == 0 ? "" : Loc.F("space.free", ValueFormatter.Bytes(_free, Loc.Instance.Localizer.Culture), ValueFormatter.Bytes(_total, Loc.Instance.Localizer.Culture), DriveName);
    public string FreeKind => _total == 0 ? "none" : Volt.Windows.Inventory.HealthCheck.SpaceLevel(_free, _total) switch { 2 => "bad", 1 => "warn", _ => "ok" };
    public string FreeLabel => FreeKind == "none" ? "" : Loc.T("space.level." + FreeKind);
    public string FreeBrush => FreeKind switch { "bad" => "CriticalBrush", "warn" => "WarningBrush", _ => "Line0Brush" };

    public override void OnShown()
    {
        if (Tab == CleanupTab) Cleanup.OnShown();
        if (!_loaded && !Busy) _ = LoadAsync();
    }

    private async Task LoadAsync(string? keepStatus = null)
    {
        Busy = true;
        Status = Loc.T("space.searching");
        try
        {
            var pending = Services.Settings.MovedFolders.ToList();
            bool elevated = Elevated;
            var (findings, drives, page, moved, open) = await Task.Run(() =>
            {
                // A move interrupted by a power loss is finished or undone before anything else is offered.
                var alive = new List<MovedFolder>();
                foreach (var m in pending)
                    try { if (FolderMover.Recover(m.Source, m.Target)) alive.Add(m); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { alive.Add(m); }
                PageFileAdvice? peak = null;
                try
                {
                    var state = PageFile.Read();
                    var shortage = Volt.Windows.Crashes.MemoryShortages.Report(Volt.Windows.Crashes.MemoryShortages.Read(), DateTime.UtcNow, 0);
                    double most = Volt.Windows.Crashes.MemoryShortages.MostPromisedMB(Services.Database.MaxValue("memory/commit/used"), Volt.Windows.Crashes.MemoryShortages.MostSinceStart(), shortage);
                    peak = new(PageFile.Advice(state.Usage.Sum(u => (long)u.AllocatedMB), state.RamMB, most, shortage?.Count ?? 0), most, PageFile.Recommend(state.RamMB, most).InitialMB, shortage?.Count ?? 0, TrayService.PageFileNote());
                }
                catch (Exception) { }
                var large = SpaceAdvisor.Find(default);
                if (EasyPart(elevated) is { } easy) large.Add(easy);
                return (large, ReadDrives(), peak, alive, OpenOnes(alive));
            });
            if (moved.Count != pending.Count) { Services.Settings.MovedFolders = moved; Services.Settings.Save(); }
            Drives = drives;
            PageAdvice = page;
            var system = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
            (_free, _total) = (system.AvailableFreeSpace, system.TotalSize);
            _used = _total - _free;
            Advice.Clear();
            Caches.Clear();
            foreach (var a in findings.Select(f => new SpaceAdvice(f, this)).OrderBy(a => a.Rank).ThenByDescending(a => a.Finding.Bytes)) (a.Finding.Kind == "cache" ? Caches : Advice).Add(a);
            Moved.Clear();
            foreach (var m in moved) Moved.Add(new MovedRow(m));
            ShowOpen(open);
            _loaded = true;
            Status = keepStatus ?? "";
        }
        catch (Exception ex) { Status = Loc.F("opt.failed", ex.Message); }
        finally
        {
            Busy = false;
            foreach (string p in new[] { nameof(HasMoved), nameof(HasCaches), nameof(HasPnpm), nameof(CachesSummary), nameof(NothingFound), nameof(UsedPercent), nameof(FreeText), nameof(FreeKind), nameof(FreeLabel), nameof(FreeBrush) }) Raise(p);
        }
    }

    /// <summary>
    /// What "Cleanup" would delete as it is preset, and what lies in the Recycle Bin: the first step for everybody in a hurry. Only of the
    /// system drive, which this page is about: a full Recycle Bin on D: gives C: nothing back.
    /// </summary>
    private static SpaceFinding? EasyPart(bool elevated)
    {
        try
        {
            string system = Path.GetPathRoot(Environment.SystemDirectory)!;
            var all = Volt.Windows.Cleanup.SystemCleaner.Analyze(Volt.Windows.Cleanup.SystemCleaner.OnDrive(Volt.Windows.Cleanup.SystemCleaner.DefaultCategories().Where(c => c.DefaultOn), system), elevated);
            long easy = all.Where(e => e.Blocked is null).Sum(e => e.Bytes), bin = Volt.Windows.Cleanup.SystemCleaner.RecycleBinSize(system).Bytes;
            return Math.Max(easy, bin) >= 100L << 20 ? new("cleanup", "", "", easy, bin >= 50L << 20 ? bin : null) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private static List<TargetDrive> ReadDrives()
    {
        string system = Path.GetPathRoot(Environment.SystemDirectory)!;
        List<DiskDetail> disks = [];
        try { disks = DiskDetails.Read(); } catch (Exception) { /* the drive type is a hint only */ }
        return DriveInfo.GetDrives()
            .Where(d => d.DriveType == DriveType.Fixed && d.IsReady && d.DriveFormat is "NTFS" or "ReFS" && !d.Name.Equals(system, StringComparison.OrdinalIgnoreCase))
            .Select(d => new TargetDrive(d.Name, d.AvailableFreeSpace,
                disks.FirstOrDefault(x => x.Volumes.Any(v => v.StartsWith(d.Name.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)))?.MediaType == "HDD"))
            .OrderBy(d => d.Rotational).ThenByDescending(d => d.Free).ToList();
    }

    private Task ActAsync(SpaceAdvice advice) => advice.Action switch
    {
        "move" => MoveAsync(advice),
        "compact" => CompactAsync(advice),
        "dockercache" => RunAsync(Loc.F("space.confirm.dockercache", ValueFormatter.Bytes(advice.Finding.Reclaimable ?? 0, Loc.Instance.Localizer.Culture)), _ =>
        {
            VirtualDisk.ClearDockerBuildCache();
            return Loc.T("space.done.dockercache");
        }),
        "hibernation" => HibernationAsync(),
        "pagefile" => OpenPageFile(),
        "copy" => CopyCommandText(advice),
        "clean" => Do(() => Tab = CleanupTab),
        "open" => Do(() => Open(advice.Finding.Path)),
        "storage" => Do(() => Open("ms-settings:storagesense")),
        "protection" => Do(() => Open("SystemPropertiesProtection.exe")),
        _ => Task.CompletedTask,
    };

    private static Task Do(Action work) { work(); return Task.CompletedTask; }

    private void Open(string what)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(what) { UseShellExecute = true }); }
        catch (Exception ex) { Status = Loc.F("opt.failed", ex.Message); }
    }

    private Task OpenPageFile()
    {
        Main.Optimization.SelectedTab = OptimizationViewModel.PageFileTab;
        Main.Navigate(Main.Optimization);
        return Task.CompletedTask;
    }

    private Task CopyCommandText(SpaceAdvice advice)
    {
        try { Clipboard.SetText(advice.Command); Status = Loc.F("space.copied", advice.Command); }
        catch (System.Runtime.InteropServices.ExternalException) { Status = Loc.T("hw.ioError"); }
        return Task.CompletedTask;
    }

    private async Task HibernationAsync()
    {
        await Main.Optimization.ApplyOneAsync("hibernate");
        await LoadAsync(Main.Optimization.Status);
    }

    private Task CompactAsync(SpaceAdvice advice)
    {
        if (advice.Finding.Kind == "docker" && VirtualDisk.DockerRunning()) { Status = Loc.T("space.text.docker.running"); return Task.CompletedTask; }
        return RunAsync(Loc.T("space.confirm.compact"), token =>
        {
            Ui(() => Phase = Loc.T("space.phase.compact"));
            long freed = VirtualDisk.StopWslAndCompact(advice.Finding.Path, token);
            return freed >= 1 << 20 ? Loc.F("space.done.compact", ValueFormatter.Bytes(freed, Loc.Instance.Localizer.Culture)) : Loc.T("space.done.compactNothing");
        }, "space.compact.cancelled");
    }

    private async Task MoveAsync(SpaceAdvice advice)
    {
        if (advice.Target is not { } drive) return;
        string source = advice.Finding.Path, target = FreeName(Path.Combine(drive.Root, "VoltMoved", advice.Finding.Name + "-" + Path.GetFileName(source)));
        string question = Loc.F("space.confirm.move", advice.Title, advice.Size, target) + (drive.Rotational && advice.Finding.Kind == "models" ? "\n\n" + Loc.T("space.confirm.hdd") : "");
        var record = new MovedFolder { Source = source, Target = target, AccessKnown = true };
        await RunAsync(question, token =>
        {
            // Recorded first: after a power loss Volt knows what to finish or undo.
            Services.Settings.MovedFolders.Add(record);
            Services.Settings.Save();
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                var result = FolderMover.Move(source, target, token, MoveReporter());
                string done = Loc.F("space.done.move", ValueFormatter.Bytes(result.Bytes, Loc.Instance.Localizer.Culture), target);
                return result.Leftover is null ? done : done + " " + Loc.F("space.leftover", result.Leftover);
            }
            catch
            {
                // As long as something is not back in its place, the note is what finds it again.
                if (!FolderMover.Unfinished(source, target)) { Services.Settings.MovedFolders.Remove(record); Services.Settings.Save(); }
                throw;
            }
        });
    }

    /// <summary>
    /// At the start: programs miss a folder whose move was cut off, so this must not wait until somebody opens the page.
    /// Returns a text for the user, or null.
    /// </summary>
    public string? FinishInterruptedMoves()
    {
        string? text = null;
        foreach (var m in Services.Settings.MovedFolders.Where(m => FolderMover.Unfinished(m.Source, m.Target)).ToList())
            try
            {
                bool moved = FolderMover.Recover(m.Source, m.Target);
                if (!Directory.Exists(m.Source)) continue;
                if (!moved) { Services.Settings.MovedFolders.Remove(m); Services.Settings.Save(); }
                if (!FolderMover.Unfinished(m.Source, m.Target)) text = Loc.F(moved ? "space.interrupted.moved" : "space.interrupted.back", m.Source, m.Target);
            }
            catch (MoveException ex) when (ex.Key == "elsewhere") { /* nothing was cut off: it goes on at this moment */ }
            catch (MoveException ex) when (ex.Key == "leftover") { text = Loc.F("space.interrupted.ask", m.Source, ex.Detail); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { text = Loc.F("space.interrupted.later", m.Source, ex.Message); }
        return text;
    }

    private Task RestoreAsync(MovedFolder moved) => RunAsync(Loc.F("space.confirm.restore", moved.Target, moved.Source), token =>
    {
        var result = FolderMover.Restore(moved.Source, moved.Target, token, MoveReporter());
        Services.Settings.MovedFolders.Remove(moved);
        Services.Settings.Save();
        if (result.Gone) return Loc.F("space.done.restoreGone", moved.Source, moved.Target);
        string done = Loc.F("space.done.restore", moved.Source);
        return result.Leftover is null ? done : done + " " + Loc.F("space.leftover", result.Leftover);
    });

    private static string FreeName(string path)
    {
        string name = path;
        for (int i = 2; Directory.Exists(name) || File.Exists(name); i++) name = $"{path}-{i}";
        return name;
    }

    private IProgress<MoveProgress> MoveReporter() => new DirectProgress(p => Ui(() =>
    {
        Progress = p.Total > 0 ? 100d * p.Done / p.Total : double.NaN;
        var culture = Loc.Instance.Localizer.Culture;
        Phase = Loc.F("space.phase." + p.Phase, ValueFormatter.Bytes(p.Done, culture), ValueFormatter.Bytes(p.Total, culture));
    }));

    private sealed class DirectProgress(Action<MoveProgress> report) : IProgress<MoveProgress>
    {
        public void Report(MoveProgress value) => report(value);
    }

    /// <summary>Asks, runs a long operation off the UI thread and refreshes the list.</summary>
    private async Task RunAsync(string question, Func<CancellationToken, string> work, string cancelled = "space.move.cancelled")
    {
        if (Busy || !Confirm.Ask(question)) return;
        using var source = new CancellationTokenSource();
        _work = source;
        Busy = true;
        Progress = double.NaN;
        Phase = Loc.T("opt.working");
        Status = "";
        Raise(nameof(Working));
        string result;
        try { result = await Task.Run(() => work(source.Token)); }
        catch (OperationCanceledException) { result = Loc.T(cancelled); }
        catch (MoveException ex) { result = Loc.T("space.error." + ex.Key) + (ex.Detail.Length > 0 ? " " + ex.Detail : ""); }
        catch (Exception ex) { result = Loc.F("opt.failed", ex.Message); }
        finally
        {
            _work = null;
            Busy = false;
            Raise(nameof(Working));
        }
        await LoadAsync(result);
    }

    public override void OnLanguageChanged()
    {
        Map.RefreshTexts();
        Cleanup.OnLanguageChanged();
        if (_loaded && !Busy) _ = LoadAsync();
        base.OnLanguageChanged();
    }
}
