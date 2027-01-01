using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Volt.Core.Localization;
using Volt.Desktop.Infrastructure;
using Volt.Windows.Inventory;
using Volt.Windows.Recovery;

namespace Volt.Desktop.ViewModels;

/// <param name="Chance">hdd, flash, ssd, unknown, raw (Windows cannot open it), locked (BitLocker), lost, lostlocked, gap or image (a copy in a file).</param>
/// <param name="Encrypted">BitLocker, but unlocked at the moment: what Volt reads is already readable.</param>
public sealed record RecoveryDrive(string Root, string Model, string FileSystem, string Chance, bool Ailing = false, string Title = "", bool Encrypted = false)
{
    public override string ToString() => string.Join("  ·  ", new[] { Title.Length > 0 ? Title : Root.TrimEnd('\\'), Model, FileSystem }.Where(s => s.Length > 0));
}

public sealed class KindChoice(string key) : ObservableObject
{
    private int _count;
    public string Key => key;
    public int Count { get => _count; set { _count = value; Raise(nameof(Title)); } }
    public string Title => Loc.F("rec.kind." + (key.Length == 0 ? "all" : key), _count.ToString("N0", Loc.Instance.Localizer.Culture));
    public override string ToString() => Title;
}

/// <summary>How the list is ordered: "" = folder by folder, otherwise all files in one list.</summary>
public sealed class OrderChoice(string key) : ObservableObject
{
    public void Refresh() => Raise(nameof(Title));
    public string Key => key;
    public string Title => Loc.T("rec.order." + (key.Length == 0 ? "folders" : key));
    public override string ToString() => Title;
}

/// <summary>A file, or a folder with all lost files below it.</summary>
public sealed class LostRow(LostFile? file, LostFolder? folder, RecoveryViewModel owner) : ObservableObject
{
    private static System.Globalization.CultureInfo C => Loc.Instance.Localizer.Culture;
    public LostFile? File => file;
    public LostFolder? Folder => folder;
    public bool IsFolder => folder is not null;
    public string Name => folder is not null ? (folder.Path == LostFolders.Unknown ? Loc.T(owner.ByDay ? "rec.day.unknown" : "rec.place.unknown") : owner.ByDay ? LostDays.Title(folder.Path, C) : folder.Name) : file!.Name;
    public string Place => folder is not null ? Loc.F("rec.folder.count", folder.Files.Count.ToString("N0", C))
        : file!.Source == LostSource.Content ? Loc.T("rec.place.content") : file.FolderUnknown ? (file.Folder.Length > 0 ? "…\\" + file.Folder : Loc.T("rec.place.unknown"))
        : owner.Browsing ? "" : "\\" + file.Folder; // inside a folder its name stands above the list

    // ---- the photo itself instead of a sign for photos: "IMG_2041" tells nobody anything ----
    private bool _asked;
    private BitmapSource? _thumb;
    /// <summary>A day is recognised by one of its photos sooner than by its date.</summary>
    internal LostFile? Cover { get; } = file ?? (owner.ByDay ? folder!.Files.FirstOrDefault(f => f.Kind == "photo" && f.State == LostState.Whole) ?? folder.Files.FirstOrDefault(f => f.Kind == "photo") : null);
    public bool IsPhoto => Cover is { Kind: "photo" };
    public double IconWidth => owner.HasPhotos ? 66 : 28;
    /// <summary>Asked for by the row when it is seen, so of a hundred thousand photos only those on the screen are read.</summary>
    public BitmapSource? Thumb
    {
        get { if (!_asked && owner.Draws(Cover)) { _asked = true; owner.Draw(this); } return _thumb; }
        internal set { _thumb = value; Raise(); }
    }
    internal void Forget() => (_asked, _thumb) = (false, null);
    public string Size { get; } = ValueFormatter.Bytes(folder?.Size ?? file!.Size, C);
    /// <summary>When it was deleted, if anybody knows, otherwise when it was last changed.</summary>
    /// <remarks>In the order of the last change the list would look unsorted next to dates of deletion.</remarks>
    public string Date => owner.ByDay ? file?.ModifiedUtc?.ToLocalTime().ToString(LostDays.DayOf(file) is null ? "d" : "t", C) ?? "" : owner.ByChange ? file?.ModifiedUtc is { } changed ? Loc.F("rec.modifiedAt", changed.ToLocalTime().ToString("d", C)) : "" : file?.DeletedUtc is { } gone ? DeletedText(gone.ToLocalTime(), file.DeletionKnown, DateTime.Now, C) : file?.ModifiedUtc?.ToLocalTime().ToString("d", C) ?? "";
    internal static string DeletedText(DateTime at, DeletionTime known, DateTime now, System.Globalization.CultureInfo culture) => known == DeletionTime.NotBefore ? Loc.F("rec.deletedAfter", at.ToString("d", culture))
        : Loc.F("rec.deletedAt", known == DeletionTime.Minute && at.Date == now.Date ? at.ToString("t", culture) : at.ToString("d", culture));
    public string State => file is null ? "" : Loc.T("rec.state." + file.State);
    public string StateKind => file?.State switch { LostState.Whole => "ok", LostState.Likely => "info", LostState.Damaged => "warn", LostState.Lost => "bad", _ => "none" };
    public string Glyph => folder is not null ? "\uE8B7" : file!.Kind switch { "photo" => "\uEB9F", "video" => "\uE8B2", "music" => "\uE8D6", "document" => "\uE8A5", "archive" => "\uE7B8", _ => "\uE7C3" };
    /// <summary>Null = a part of the folder.</summary>
    public bool? Selected
    {
        get => file is not null ? owner.IsSelected(file) : owner.SelectedIn(folder!);
        set { owner.Select(folder?.Files ?? [file!], value == true); Raise(); }
    }
    public void Refresh() { Raise(nameof(Selected)); Raise(nameof(Thumb)); }
}

/// <summary>Finds deleted files and saves them to another drive. The searched drive is only read.</summary>
public sealed class RecoveryViewModel : PageViewModel
{
    private const int MostRows = 3000;
    private static readonly string[] Kinds = ["", "photo", "video", "music", "document", "archive", "other"];

    private FileRecovery? _recovery;
    private RecoveryResult? _result;
    private CancellationTokenSource? _run, _finish;
    private bool _sweeping;
    /// <summary>Reading the drive takes hours; what has been found so far can be shown at any time.</summary>
    public RelayCommand FinishCommand { get; }
    public bool CanFinish => _sweeping && _finish is { IsCancellationRequested: false };
    /// <summary>Next to "Show what was found" the other button throws the finds away, so it must say so.</summary>
    public string StopText => Loc.T(CanFinish ? "common.cancel" : "common.stop");
    private string _left = "";
    public string Left { get => _left; private set => Set(ref _left, value); }

    /// <summary>"about 1 h 20 min left", or nothing while it is too early to tell.</summary>
    internal static string LeftText(TimeSpan passed, double done)
    {
        if (passed.TotalSeconds < 20 || done is < 0.003 or >= 1) return "";
        double minutes = passed.TotalMinutes * (1 - done) / done;
        return minutes < 1 ? Loc.T("rec.left.soon") : minutes < 60 ? Loc.F("rec.left.minutes", (int)Math.Round(minutes)) : (int)minutes % 60 < 5 ? Loc.F("rec.left.hour", (int)minutes / 60) : Loc.F("rec.left.hours", (int)minutes / 60, (int)minutes % 60 / 5 * 5);
    }
    private Task _work = Task.CompletedTask;
    private int _chosen;
    private long _chosenBytes;
    private RecoveryDrive? _drive;
    private LostRow? _current;
    private List<LostRow> _rows = [];
    private string _filter = "", _status = "", _outcome = "", _text = "", _savedTo = "";
    private bool _lost, _saving;
    private int _kind, _matches, _previewNumber, _filterNumber;
    private string _path = "";
    /// <summary>The way that led here; one step can go several folders deep.</summary>
    private readonly Stack<string> _above = new();
    private double _percent;
    private BitmapSource? _picture;

    public RecoveryViewModel(MainViewModel main) : base(main)
    {
        DeeperCommand = new RelayCommand(() => _ = ScanAsync(thorough: true), () => !Running && CanDeepen);
        StartCommand = new RelayCommand(() => _ = ScanAsync(), () => !Running && Drive is not null && Drive.Chance is not ("locked" or "lostlocked") && (Elevated || Drive.Chance == "image"));
        CopyCommand = new RelayCommand(ChooseAndCopy, () => !Running && CanCopy);
        OpenImageCommand = new RelayCommand(() =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Title = Loc.T("rec.image.open"), Filter = "*.img|*.img;*.dd;*.bin;*.raw|*.*|*.*" };
            if (dialog.ShowDialog() == true) UseImage(dialog.FileName);
        }, () => !Running);
        StopCommand = new RelayCommand(() => _run?.Cancel(), () => Running);
        FinishCommand = new RelayCommand(() => { _finish?.Cancel(); Raise(nameof(CanFinish)); Raise(nameof(StopText)); CommandManager.InvalidateRequerySuggested(); }, () => CanFinish);
        SelectAllCommand = new RelayCommand(() => { bool all = Shown.Any(f => !f.Chosen); Select(Shown, all); foreach (var row in _rows) row.Refresh(); }, () => _rows.Count > 0 && !Running);
        EnterCommand = new RelayCommand(p => { if ((p as LostRow ?? Current)?.Folder is { } folder) { _above.Push(_path); Go(folder.Path); } });
        UpCommand = new RelayCommand(() => Go(_above.TryPop(out string? above) ? above : LostFolders.Parent(_path)), () => CanGoUp);
        SaveCommand = new RelayCommand(ChooseAndSave, () => _chosen > 0 && !Running);
        OpenCommand = new RelayCommand(() => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{_savedTo}\"")), () => _savedTo.Length > 0);
        AgainCommand = new RelayCommand(Reset, () => !Running);
        SaveDraftsCommand = new RelayCommand(ChooseDrafts, () => _drafts.Count > 0 && !Running);
    }

    public RelayCommand StartCommand { get; }
    /// <summary>
    /// The thorough search is no question at the beginning: nobody knows then whether he needs it. It is offered with the result.
    /// </summary>
    public RelayCommand DeeperCommand { get; }
    private bool _deep;
    private string _searched = "";
    public bool CanDeepen => _result is { } r && (!_deep || r.Share < 1);
    /// <summary>Not one file that could be saved; what the filters hide is a different matter.</summary>
    public bool NoneFound => _result is { } r && r.Files.All(f => f.State == LostState.Lost);
    /// <summary>
    /// Always the next step when nothing was found. A drive that erases deleted files by itself is no reason to advise against it:
    /// on a card that Windows calls such a one, formatted by mistake, the quick search found nothing and this one every photo.
    /// </summary>
    public bool DeeperHelps => NoneFound && CanDeepen;
    public bool DeeperAbove => CanDeepen && !DeeperHelps;
    public string NoneText => !NoneFound ? "" : !CanDeepen ? Loc.T("rec.none.deep") + " " + Loc.T("rec.none.elsewhere")
        : _result!.Trim == true ? Loc.T("rec.none.ssd") + " " + Loc.T("rec.deeper.text") + "\n\n" + Loc.T("rec.none.elsewhere") : Loc.T("rec.deeper.text");
    /// <summary>As long as the files are not back, also during a search of hours. The copy in a file may be used as one likes.</summary>
    public bool ShowRule => (Setup || Running && !_saving) && Drive?.Chance != "image";
    public string SavedTo => _savedTo;
    public RelayCommand CopyCommand { get; }
    public RelayCommand OpenImageCommand { get; }
    /// <summary>Only where it is the better way: reading a sound drive twice would be a waste.</summary>
    public bool CanCopy => Elevated && Drive is { } d && d.Chance is not ("image" or "locked" or "lostlocked") && (d.Ailing || d.Chance is "raw" or "lost");
    public RelayCommand StopCommand { get; }
    public RelayCommand SelectAllCommand { get; }
    public RelayCommand EnterCommand { get; }
    public RelayCommand UpCommand { get; }
    public RelayCommand SaveCommand { get; }
    public RelayCommand OpenCommand { get; }
    public RelayCommand AgainCommand { get; }
    public RelayCommand RestartAdminCommand => Main.Overview.RestartElevatedCommand;

    private static System.Globalization.CultureInfo C => Loc.Instance.Localizer.Culture;
    public bool Elevated => Services.Elevated;
    public bool NeedsAdmin => !Elevated && !HasResult;
    public bool Running => _run is not null;
    public bool Setup => !HasResult && !Running;
    public bool HasResult => _result is not null;
    public bool ShowList => _result is { Files.Count: > 0 };
    public string Status { get => _status; private set => Set(ref _status, value); }
    public string Outcome { get => _outcome; private set { if (Set(ref _outcome, value)) Raise(nameof(HasOutcome)); } }
    public bool HasOutcome => Outcome.Length > 0;
    public double Percent { get => _percent; private set => Set(ref _percent, value); }

    // ---- where to look ----
    public List<RecoveryDrive> Drives { get; private set; } = [];
    public RecoveryDrive? Drive
    {
        get => _drive;
        set { if (value is null || !Set(ref _drive, value)) return; foreach (string p in new[] { nameof(ChanceTitle), nameof(ChanceText), nameof(ChanceKind), nameof(CanCopy), nameof(ShowRule) }) Raise(p); CommandManager.InvalidateRequerySuggested(); }
    }
    public string ChanceTitle => Drive is null ? "" : Loc.T("rec.chance." + Drive.Chance);
    public string ChanceText => Drive is null ? "" : (Drive.Ailing ? Loc.T("rec.ailing") + " " + (Drive.Encrypted ? Loc.T("rec.ailing.unlocked") + " " : "") : "") + Loc.T($"rec.chance.{Drive.Chance}.text") + (Drive.Chance is "hdd" or "ssd" or "unknown" && Drive.Root.Equals(Path.GetPathRoot(Environment.SystemDirectory), StringComparison.OrdinalIgnoreCase) ? " " + Loc.T("rec.chance.system") : "");
    public string ChanceKind => Drive?.Chance switch { "locked" or "lostlocked" => "bad", _ when Drive?.Ailing == true => "bad", "hdd" or "flash" or "lost" => "ok", "ssd" or "raw" or "gap" => "warn", _ => "info" };

    private IReadOnlyList<Draft> _drafts = [];
    public RelayCommand SaveDraftsCommand { get; }
    public bool HasDrafts => Setup && _drafts.Count > 0;
    public string DraftsTitle => Loc.F("rec.drafts", _drafts.Count.ToString("N0", C));
    public string DraftsList => string.Join("\n", _drafts.Take(4).Select(d => $"{d.Name}  ·  {d.ChangedUtc.ToLocalTime().ToString("g", C)}")) + (_drafts.Count > 4 ? "\n" + Loc.F("rec.drafts.more", (_drafts.Count - 4).ToString("N0", C)) : "");

    internal void ShowDrafts(IReadOnlyList<Draft> drafts)
    {
        _drafts = drafts;
        foreach (string p in new[] { nameof(HasDrafts), nameof(DraftsTitle), nameof(DraftsList) }) Raise(p);
        CommandManager.InvalidateRequerySuggested();
    }

    private void ChooseDrafts()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("rec.drafts.save"), InitialDirectory = SuggestedTarget() ?? "" };
        if (dialog.ShowDialog() == true) _ = SaveDraftsAsync(dialog.FolderName);
    }

    /// <summary>Replaceable for tests.</summary>
    internal Func<string, bool> Sure { get; set; } = text => Confirm.Ask(text, MessageBoxImage.Warning);

    /// <remarks>
    /// A question and no refusal as for deleted files: whoever only misses a document has deleted nothing, and many a PC has a single drive.
    /// </remarks>
    internal async Task SaveDraftsAsync(string folder)
    {
        if (Drive is { } drive)
        {
            using var chosen = new FileRecovery(drive.Root);
            if (chosen.WritesTo(folder) && !Sure(Loc.T("rec.drafts.sameDrive"))) return;
        }
        var drafts = _drafts;
        int done = await Task.Run(() => Drafts.Save(drafts, folder));
        _savedTo = folder;
        Outcome = Loc.F("rec.drafts.saved", done, drafts.Count);
        Raise(nameof(SavedTo));
        CommandManager.InvalidateRequerySuggested();
    }

    public override void OnShown()
    {
        if (Running || HasResult) return;
        _ = LoadAsync();
        _ = LoadDraftsAsync();
    }

    private async Task LoadDraftsAsync() => ShowDrafts(await Task.Run(Drafts.Find));

    private async Task LoadAsync()
    {
        var drives = await Task.Run(() =>
        {
            List<DiskDetail> disks;
            try { disks = DiskDetails.Read(); } catch (Exception) { disks = []; }
            var list = new List<RecoveryDrive>();
            static bool Ailing(DiskDetail? disk) => disk is not null && Volt.Windows.Inventory.DiskVerdict.Of(disk).Level is Volt.Windows.Inventory.HealthLevel.Warning or Volt.Windows.Inventory.HealthLevel.Problem;
            foreach (var d in DriveInfo.GetDrives())
                try
                {
                    if (d.DriveType is not (DriveType.Fixed or DriveType.Removable)) continue;
                    if (!d.IsReady)
                    {
                        if (FileRecovery.Unopened(d.Name) is { } state) list.Add(new(d.Name, disks.FirstOrDefault(x => x.Volumes.Any(v => v.StartsWith(d.Name[..2], StringComparison.OrdinalIgnoreCase)))?.Model ?? "", state == "locked" ? "BitLocker" : "RAW", state));
                        continue;
                    }
                    if (d.DriveFormat is not ("NTFS" or "exFAT" or "FAT32" or "FAT")) continue;
                    var disk = disks.FirstOrDefault(x => x.Volumes.Any(v => v.StartsWith(d.Name[..2], StringComparison.OrdinalIgnoreCase)));
                    string chance = d.DriveType == DriveType.Removable || disk?.Interface == "USB" && disk.MediaType != "HDD" ? "flash" : disk?.MediaType switch { "HDD" => "hdd", "SSD" => "ssd", _ => "unknown" };
                    list.Add(new(d.Name, disk?.Model ?? "", d.DriveFormat, chance, Ailing(disk), Encrypted: Volt.Windows.Inventory.DriveEncryption.Protected(d.Name) == true));
                }
                catch (IOException) { /* card reader without a card */ }
                catch (UnauthorizedAccessException) { }
            // Partitions that were deleted or got lost with their table have no letter and are not in the list of Windows.
            if (Elevated)
                foreach (var disk in disks.Where(d => d.DiskNumber >= 0).DistinctBy(d => d.DiskNumber))
                    foreach (var p in LostPartitions.Find(disk.DiskNumber))
                        list.Add(new(p.Address, disk.Model, p.FileSystem, p.FileSystem switch { "" => "gap", "BitLocker" => "lostlocked", _ => "lost" }, Ailing(disk), Title: Loc.F(p.FileSystem.Length > 0 ? "rec.drive.lost" : "rec.drive.gap", ValueFormatter.Bytes(p.Length, C))));
            return list;
        });
        if (Running || HasResult) return;
        string? keep = Drive?.Root;
        Drives = [.. drives, .. Drives.Where(d => d.Chance == "image" && File.Exists(d.Root))];
        Raise(nameof(Drives));
        _drive = null;
        Drive = Drives.FirstOrDefault(d => d.Root == keep) ?? Drives.FirstOrDefault(d => d.Chance is "raw" or "lost") ?? Drives.FirstOrDefault(d => d.Chance == "flash") ?? Drives.FirstOrDefault(d => d.Chance == "hdd") ?? Drives.FirstOrDefault();
    }

    // ---- copy of a failing drive ----
    private void UseImage(string path)
    {
        Drives = [.. Drives.Where(d => d.Root != path), new(path, Path.GetFileName(path), "", "image")];
        Raise(nameof(Drives));
        Drive = Drives[^1];
    }

    private void ChooseAndCopy()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("rec.image.target") };
        if (dialog.ShowDialog() == true) _ = CopyAsync(dialog.FolderName);
    }

    internal async Task CopyAsync(string folder)
    {
        if (Running || Drive is not { } drive) return;
        using var source = new CancellationTokenSource();
        (_run, _sweeping, Left, Percent, Outcome, _savedTo) = (source, false, "", 0, "", "");
        Status = Loc.T("rec.image.begins");
        Changed();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        double? first = null;
        long last = 0;
        var work = Task.Run(() => DriveImage.Copy(drive.Root, folder, p =>
        {
            if (Environment.TickCount64 - last < 250) return;
            last = Environment.TickCount64;
            Ui(() =>
            {
                if (!Running) return;
                first ??= p.Done; // a copy that goes on begins in the middle
                Percent = p.Done * 100;
                Status = Loc.F(p.Retrying ? "rec.image.retry" : "rec.image.step", ValueFormatter.Bytes(p.Bytes, C), ValueFormatter.Bytes(p.Total, C), ValueFormatter.Bytes(p.Missing, C));
                Left = p.Retrying || first >= 1 ? "" : LeftText(clock.Elapsed, (p.Done - first.Value) / (1 - first.Value));
            });
        }, source.Token));
        _work = work;
        try
        {
            var r = await work;
            _savedTo = r.Stopped == "large" ? "" : folder;
            string missing = r.Missing > 0 && r.Stopped is null ? " " + Loc.F("rec.image.missing", ValueFormatter.Bytes(r.Missing, C)) : "";
            Outcome = r.Stopped is null ? Loc.T("rec.image.done") + missing : Loc.F("rec.image.stopped." + r.Stopped, (r.Done * 100).ToString("0", C));
            if (r.Stopped != "large") UseImage(r.Path);
        }
        catch (InvalidOperationException) { Outcome = Loc.T("rec.sameDrive"); }
        catch (Exception ex) { Outcome = Loc.F("rec.failed", ex.Message); }
        finally { _run = null; (Status, Left) = ("", ""); Changed(); }
    }

    /// <summary>Made-up drives that Windows cannot open, for design checks.</summary>
    internal void ShowExample(bool locked)
    {
        Drives = [.. Drives, new("X:\\", "Example Flash 64GB", "RAW", "raw"), new("Y:\\", "Example SSD 1TB", "BitLocker", "locked")];
        Raise(nameof(Drives));
        Drive = Drives[locked ? ^1 : ^2];
    }

    /// <summary>A made-up portrait in the preview, for design checks.</summary>
    internal void ShowPicture()
    {
        _previewNumber++;
        const int w = 480, h = 640;
        var dots = new byte[w * h * 3];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) (dots[(y * w + x) * 3], dots[(y * w + x) * 3 + 1], dots[(y * w + x) * 3 + 2]) = ((byte)(x * 255 / w), (byte)(y * 255 / h), (byte)(x < 12 || y < 12 || x >= w - 12 || y >= h - 12 ? 0 : 160));
        Picture = BitmapSource.Create(w, h, 96, 96, System.Windows.Media.PixelFormats.Rgb24, null, dots, w * 3);
    }

    /// <summary>As many as an old drive gives, all in one folder: only the rows that are seen may be built.</summary>
    internal static List<LostFile> ManyFiles(int count) => [.. Enumerable.Range(0, count).Select(i => new LostFile
    { Name = $"IMG_{i:000000}.jpg", Folder = "", Size = 4_000_000 + i, Source = LostSource.FileTable, DeletedUtc = DateTime.UtcNow.AddMinutes(-i), DeletionKnown = DeletionTime.Minute, ModifiedUtc = DateTime.UtcNow.AddDays(-100), State = LostState.Whole })];

    /// <summary>A made-up result, for design checks.</summary>
    /// <param name="files">Instead of the few usual ones, for measurements.</param>
    internal async Task ShowListAsync(string order, List<LostFile>? files = null, long unreadable = 0)
    {
        if (order is "empty" or "trimmed") files = [];
        var now = DateTime.UtcNow;
        LostFile F(string name, string folder, long kb, double days, DeletionTime known, LostState state, double age) => new()
        { Name = name, Folder = folder, Size = kb * 1024, Source = LostSource.FileTable, DeletedUtc = now.AddDays(-days), DeletionKnown = known, ModifiedUtc = now.AddDays(-days - age), State = state };
        _result = new(files ?? [F("IMG_2041.jpg", "Photos\\Summer", 4210, 0.004, DeletionTime.Minute, LostState.Whole, 160), F("IMG_2042.jpg", "Photos\\Summer", 3980, 0.0045, DeletionTime.Minute, LostState.Whole, 160),
            F("Report 2026.docx", "Documents\\Work", 312, 0.02, DeletionTime.Minute, LostState.Whole, 3), F("budget.xlsx", "Documents", 88, 2, DeletionTime.Day, LostState.Likely, 40),
            F("birthday.mp4", "Video", 812_400, 9, DeletionTime.Day, LostState.Damaged, 300), F("notes.txt", "Documents", 6, 31, DeletionTime.NotBefore, LostState.Likely, 500), F("song.mp3", "Music\\Old", 7120, 64, DeletionTime.NotBefore, LostState.Whole, 900)], order == "trimmed", order != "trimmed", 0, unreadable);
        OfferOrders();
        await CountKindsAsync();
        _order = Math.Max(0, OrderChoices.ToList().FindIndex(o => o.Key == order));
        Raise(nameof(Order));
        await FilterAsync();
        Changed();
    }

    /// <summary>The thorough search in the middle of a drive, for design checks.</summary>
    internal void ShowRunning()
    {
        (_run, _finish, _sweeping, Percent) = (new(), new(), true, 27);
        Status = Loc.F("rec.step.sweep", 48_213.ToString("N0", C));
        Left = LeftText(TimeSpan.FromMinutes(37), 0.38);
        Changed();
    }

    /// <param name="image">Image file of a volume instead of the chosen drive (tests).</param>
    /// <param name="thorough">After a quick search. Its finds stay until there are new ones: who cancels after an hour must not stand there with nothing.</param>
    internal async Task ScanAsync(string? image = null, bool thorough = false)
    {
        if (Running || image is null && Drive is null && !(thorough && _searched.Length > 0)) return;
        string root = image ?? (thorough && _searched.Length > 0 ? _searched : Drive!.Root);
        var (before, finds, deepBefore) = thorough ? (_recovery, _result, _deep) : (null, null, false);
        if (finds is not null) _recovery = null; // not closed yet
        Reset();
        _searched = root;
        async Task BackAsync(string why)
        {
            if (finds is null) { Status = why; return; }
            (_recovery, _result, _deep) = (before, finds, deepBefore);
            foreach (var f in finds.Files) if (f.Chosen) { _chosen++; _chosenBytes += f.Size; }
            Outcome = why;
            await CountKindsAsync();
            await FilterAsync();
        }
        using var source = new CancellationTokenSource();
        using var finish = new CancellationTokenSource();
        (_run, _finish, _sweeping, Left) = (source, finish, false, "");
        System.Diagnostics.Stopwatch? sweep = null;
        Percent = 0;
        Status = Loc.T("rec.step.table");
        Changed();
        var recovery = new FileRecovery(root);
        var options = new RecoveryOptions { ByContent = thorough };
        // Handled on this thread in order; steps are weighted by how long they usually take.
        bool deep = options.ByContent;
        var progress = new Progress<RecoveryProgress>(p =>
        {
            if (!Running || _saving) return;
            // The thorough search spends nearly all its time reading the free space.
            deep |= p.Step == "sweep";
            if (_sweeping != (p.Step == "sweep")) { _sweeping = !_sweeping; Raise(nameof(CanFinish)); Raise(nameof(StopText)); CommandManager.InvalidateRequerySuggested(); }
            if (_sweeping) sweep ??= System.Diagnostics.Stopwatch.StartNew();
            Left = _sweeping ? LeftText(sweep!.Elapsed, p.Done) : "";
            double from = deep ? 70 : 0, most = deep ? 15 : 100;
            Percent = p.Step switch { "sweep" => p.Done * from, "table" => from + p.Done * most * 0.3, "shadow" => from + most * (0.3 + p.Done * 0.2), "check" => from + most * (0.5 + p.Done * 0.5), "content" => 85 + p.Done * 15, _ => 0 };
            Status = Loc.F("rec.step." + p.Step, p.Found.ToString("N0", C));
        });
        var work = Task.Run(() => recovery.Scan(options, progress, source.Token, finish.Token));
        _work = work;
        try
        {
            var found = await work;
            // The surest finds first, then the newest. A million entries take a moment, so not on this thread.
            await Task.Run(() => found.Files.Sort((a, b) => a.State != b.State ? a.State.CompareTo(b.State) : Nullable.Compare(b.DeletedUtc ?? b.ModifiedUtc, a.DeletedUtc ?? a.ModifiedUtc)));
            _result = found;
            _recovery = recovery;
            _deep = deep;
            // What was ticked before is still wanted, and most of it is among the new finds as well.
            var ticked = finds?.Files.Where(f => f.Chosen).Select(FileRecovery.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (ticked is { Count: > 0 }) foreach (var f in found.Files) if (f.State != LostState.Lost && ticked.Contains(FileRecovery.Key(f))) Choose(f, true);
            before?.Dispose();
            Status = "";
            OfferOrders();
            await CountKindsAsync();
            await FilterAsync();
        }
        catch (OperationCanceledException) { recovery.Dispose(); await BackAsync(finds is null ? Loc.T("rec.stopped") : ""); }
        catch (DriveGoneException) { recovery.Dispose(); await BackAsync(Loc.T("rec.gone")); }
        catch (LockedVolumeException) { recovery.Dispose(); await BackAsync(Loc.T("rec.chance.locked.text")); }
        catch (Exception ex) { recovery.Dispose(); await BackAsync(Loc.F("rec.failed", ex.Message)); }
        finally
        {
            (_run, _finish, _sweeping, Left) = (null, null, false, "");
            Changed();
            // Nothing is read for pictures while a search runs, and the rows are already there when it ends.
            foreach (var row in _rows) row.Refresh();
            _ = PreviewAsync(Current?.File);
        }
    }

    private void Reset()
    {
        _recovery?.Dispose();
        _recovery = null;
        _result = null;
        _deep = false;
        (_chosen, _chosenBytes) = (0, 0);
        _rows = [];
        foreach (var row in _wanted) row.Forget();
        _wanted.Clear();
        _drawn.Clear();
        Shown = [];
        _path = "";
        _above.Clear();
        _filterNumber++;
        Current = null;
        Status = Outcome = _savedTo = "";
        Changed();
    }

    private void Changed() { RaiseAll(); CommandManager.InvalidateRequerySuggested(); }

    // ---- results ----
    private List<LostFile> Shown { get; set; } = [];
    public List<LostRow> Rows => _rows;
    public string FilterText { get => _filter; set { if (!Set(ref _filter, value)) return; if (ByDay) Top(); _ = FilterAsync(); } }
    /// <summary>The same objects all the time: a new list would clear the choice in the box.</summary>
    public IReadOnlyList<KindChoice> KindChoices { get; } = Kinds.Select(k => new KindChoice(k)).ToList();
    /// <summary>Not on the thread of the window: with half a million files it would stand still for half a second.</summary>
    private async Task CountKindsAsync()
    {
        var (result, lost) = (_result, ShowLost);
        var counts = result is null ? [] : await Task.Run(() => result.Files.Where(f => lost || f.State != LostState.Lost).GroupBy(f => f.Kind).ToDictionary(g => g.Key, g => g.Count()));
        if (result != _result || lost != ShowLost) return; // counted for something that is no longer shown
        foreach (var k in KindChoices) k.Count = k.Key.Length == 0 ? counts.Values.Sum() : counts.GetValueOrDefault(k.Key);
    }
    public int Kind { get => _kind; set { if (value >= 0 && Set(ref _kind, value)) _ = FilterAsync(); } }
    private int _order;
    /// <summary>"Recently deleted" is offered only when the time is known for at least one file. The list itself stays: a new one would clear the choice in the box.</summary>
    public ObservableCollection<OrderChoice> OrderChoices { get; } = [new(""), new("newest"), new("largest"), new("days")];
    public int Order { get => _order; set { bool days = ByDay; if (value < 0 || !Set(ref _order, value)) return; if (days != ByDay) Top(); _ = FilterAsync(); } }
    /// <summary>The way into folders means nothing among days, and the other way round.</summary>
    private void Top() { _path = ""; _above.Clear(); }
    internal bool ByDay => OrderKey == "days";
    internal bool ByChange => OrderKey == "newest";
    private string OrderKey => _order < OrderChoices.Count ? OrderChoices[_order].Key : "";
    private void OfferOrders()
    {
        _order = 0;
        Raise(nameof(Order));
        bool known = _result?.Files.Any(f => f.DeletedUtc is not null) == true, offered = OrderChoices[1].Key == "deleted";
        if (known && !offered) OrderChoices.Insert(1, new("deleted"));
        else if (!known && offered) OrderChoices.RemoveAt(1);
    }

    internal static IEnumerable<LostFile> Sorted(IEnumerable<LostFile> files, string order) => order switch
    {
        "deleted" => files.OrderByDescending(f => f.DeletedUtc ?? DateTime.MinValue).ThenByDescending(f => f.Change).ThenByDescending(f => f.ModifiedUtc ?? DateTime.MinValue),
        "newest" => files.OrderByDescending(f => f.ModifiedUtc ?? DateTime.MinValue),
        "largest" => files.OrderByDescending(f => f.Size),
        _ => files,
    };

    public bool ShowLost { get => _lost; set { if (!Set(ref _lost, value)) return; _ = CountKindsAsync(); _ = FilterAsync(); } }

    public string Summary
    {
        get
        {
            if (_result is null) return "";
            int listed = _result.Files.Count(f => f.State == LostState.Lost), lost = listed + _result.LostUnlisted;
            string s = NoneFound && lost == 0 ? "" : Loc.F("rec.summary", (_result.Files.Count - listed).ToString("N0", C), lost.ToString("N0", C));
            if (_result.Hidden > 0) s += " " + Loc.F("rec.summary.hidden", _result.Hidden.ToString("N0", C));
            if (_result.BadBytes > 0) s += " " + Loc.T("rec.summary.bad");
            if (_result.Share < 1) s += " " + Loc.F("rec.summary.share", (_result.Share * 100).ToString("0", C));
            if (_result.TableDamaged) s += " " + Loc.T("rec.summary.table");
            if (_result.BrokenFolders > 0) s += " " + Loc.T("rec.summary.folders");
            if (_result.FilmsLeft > 0) s += " " + Loc.F("rec.summary.films", _result.FilmsLeft.ToString("N0", C));
            if (_result.BrokenRecords > 0) s += " " + Loc.F("rec.summary.broken", _result.BrokenRecords.ToString("N0", C));
            return s.TrimStart();
        }
    }
    public string Limit => _matches > MostRows ? Loc.F("rec.limit", MostRows.ToString("N0", C), _matches.ToString("N0", C)) : "";
    public bool Nothing => ShowList && !NoneFound && _matches == 0;

    /// <summary>Without words to look for the result is shown folder by folder, otherwise as one list.</summary>
    internal bool Browsing => string.IsNullOrWhiteSpace(FilterText) && OrderKey.Length == 0;
    public bool CanGoUp => HasResult && (Browsing || ByDay) && _path.Length > 0;
    public string PathText => !HasResult ? "" : ByDay ? (_path == LostFolders.Unknown ? Loc.T("rec.day.unknown") : LostDays.Title(_path, C)) : !Browsing ? Loc.F("rec.path.search", _matches.ToString("N0", C)) : _path == LostFolders.Unknown ? Loc.T("rec.place.unknown") : _path.Length == 0 ? "" : "\\" + _path;
    private void Go(string path) { _path = path; _ = FilterAsync(); }

    private async Task FilterAsync()
    {
        if (_result is not { } result) return;
        int number = ++_filterNumber;
        var search = new LostSearch(FilterText, C);
        string kind = Kinds[Kind], path = _path, order = OrderKey;
        bool browse = Browsing, byDay = ByDay, lost = ShowLost;
        var (shown, folders, files) = await Task.Run(() =>
        {
            var all = result.Files.Where(f => (lost || f.State != LostState.Lost) && (kind.Length == 0 || f.Kind == kind) && search.Fits(f));
            if (byDay) { var (days, inDay) = LostDays.Open(all, path); return (days.SelectMany(g => g.Files).Concat(inDay).ToList(), days, inDay); }
            if (!browse) { var list = Sorted(all, order).ToList(); return (list, new List<LostFolder>(), list); }
            var (inside, direct) = LostFolders.Open(all, path, largestFirst: kind.Length > 0);
            return (inside.SelectMany(g => g.Files).Concat(direct).ToList(), inside, direct);
        });
        if (number != _filterNumber) return; // something newer was asked for
        Shown = shown;
        _matches = folders.Count + files.Count;
        _rows = folders.Select(g => new LostRow(null, g, this)).Concat(files.Select(f => new LostRow(f, null, this))).Take(MostRows).ToList();
        HasPhotos = _rows.Any(r => r.IsPhoto);
        foreach (string p in new[] { nameof(Rows), nameof(Limit), nameof(Nothing), nameof(PathText), nameof(CanGoUp) }) Raise(p);
        CommandManager.InvalidateRequerySuggested();
        Current = _rows.FirstOrDefault();
    }

    // ---- small pictures in the list ----
    /// <summary>As many wait at most; whoever leafs on does not want what he has passed. And so many stay in memory.</summary>
    private const int MostWaiting = 60, MostDrawn = 400;
    private readonly List<LostRow> _wanted = [];
    private readonly Queue<LostRow> _drawn = new();
    private bool _drawing;
    public bool HasPhotos { get; private set; }
    /// <summary>Every look at a failing drive may be its last, and it belongs to the files that are saved.</summary>
    internal bool Draws(LostFile? f) => f is { Kind: "photo", State: not LostState.Lost, Size: < 40 << 20, DriveFails: false } && !Running && _result is { BadBytes: 0 } && Drive?.Ailing != true;
    internal void Draw(LostRow row) { _wanted.Add(row); if (!_drawing) _ = DrawAsync(); }
    private async Task DrawAsync()
    {
        _drawing = true;
        try
        {
            await Task.Delay(80); // leafing fast
            while (_wanted.Count > 0)
            {
                int passed = Running ? _wanted.Count : Math.Max(0, _wanted.Count - MostWaiting);
                foreach (var gone in _wanted[..passed]) gone.Forget();
                _wanted.RemoveRange(0, passed);
                if (_wanted.Count == 0) break;
                var row = _wanted[0];
                _wanted.RemoveAt(0);
                if (!Draws(row.Cover)) { row.Forget(); continue; } // the drive has begun to fail while others waited
                var (picture, note) = await Task.Run(() => Load(row.Cover!, 132));
                if (picture is null || note.Length > 0) continue; // the little picture inside a file looks fine although the file is damaged
                row.Thumb = picture;
                _drawn.Enqueue(row);
                if (_drawn.Count > MostDrawn) _drawn.Dequeue().Forget();
            }
        }
        finally { _drawing = false; }
    }

    public bool IsSelected(LostFile f) => f.Chosen;
    public bool? SelectedIn(LostFolder folder)
    {
        if (_chosen == 0) return false;
        bool any = false, all = true;
        foreach (var f in folder.Files) { if (f.Chosen) any = true; else all = false; if (any && !all) return null; }
        return any;
    }
    public void Select(IReadOnlyList<LostFile> files, bool on) { foreach (var f in files) Choose(f, on); RaiseSelection(); }
    private void Choose(LostFile f, bool on)
    {
        if (f.Chosen == on) return;
        f.Chosen = on;
        _chosen += on ? 1 : -1;
        _chosenBytes += on ? f.Size : -f.Size;
    }
    private void RaiseSelection() { Raise(nameof(SaveText)); CommandManager.InvalidateRequerySuggested(); }
    public string SaveText => _chosen == 0 ? Loc.T("rec.save") : Loc.F("rec.save.n", _chosen.ToString("N0", C), ValueFormatter.Bytes(_chosenBytes, C));

    // ---- preview ----
    public LostRow? Current { get => _current; set { if (Set(ref _current, value)) _ = PreviewAsync(value?.File); } }
    public BitmapSource? Picture { get => _picture; private set => Set(ref _picture, value); }
    public string PreviewText { get => _text; private set => Set(ref _text, value); }
    private string AboutFolder(LostFolder g)
    {
        int whole = g.Files.Count(f => f.State is LostState.Whole or LostState.Likely), damaged = g.Files.Count(f => f.State == LostState.Damaged), lost = g.Files.Count - whole - damaged;
        return Loc.F("rec.folder.about", whole.ToString("N0", C), damaged.ToString("N0", C)) + (lost > 0 ? " " + Loc.F("rec.folder.lost", lost.ToString("N0", C)) : "");
    }
    public string Explanation => About + (Current?.File is { LetterTold: true } ? "\n\n" + Loc.T("rec.why.letter") : "") + (Current?.File is { Locked: true } ? "\n\n" + Loc.T("rec.why.password") : "");
    private string About => Current?.Folder is { } g ? AboutFolder(g) : Current?.File is not { } f ? "" : f.Zeros ? Loc.T("rec.why.zeros") : f.Encrypted ? Loc.T("rec.why.encrypted")
        : f.Source switch
        {
            LostSource.RecycleBin => Loc.T("rec.why.bin"), LostSource.ShadowCopy => Loc.T("rec.why.shadow"),
            _ when f.State == LostState.Lost => Loc.T("rec.why.overwritten"),
            _ when f.Intact < 0.9999 => Loc.F("rec.why.partly", ((1 - f.Intact) * 100).ToString("0", C)),
            _ when f.State == LostState.Damaged => Loc.T("rec.why.foreign"),
            _ when f.State == LostState.Whole => Loc.T("rec.why.whole"),
            _ => Loc.T(f.Guessed ? "rec.why.guessed" : "rec.why.likely"),
        };

    private async Task PreviewAsync(LostFile? file)
    {
        int number = ++_previewNumber;
        Picture = null;
        PreviewText = "";
        Raise(nameof(Explanation));
        if (file is null || file.State == LostState.Lost || Running) return;
        await Task.Delay(120); // moving through the list with the arrow keys
        if (number != _previewNumber) return;
        var (picture, text) = await Task.Run(() => Load(file));
        if (number != _previewNumber) return;
        Picture = picture;
        PreviewText = text;
    }

    private static Rotation Turn(int held) => held switch { 3 => Rotation.Rotate180, 6 => Rotation.Rotate90, 8 => Rotation.Rotate270, _ => Rotation.Rotate0 };

    /// <summary>
    /// Phones save every photo lying and note how it was held. Without that note portraits are shown on their side. Only for JPEG:
    /// for HEIC and raw files Windows may have turned the picture already and leaves the note in place.
    /// </summary>
    /// <returns>0 when there is no note.</returns>
    private static int Held(Stream from)
    {
        long start = from.Position;
        try
        {
            if (from.ReadByte() != 0xFF || from.ReadByte() != 0xD8) return 0;
            from.Position = start;
            var frame = BitmapFrame.Create(from, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
            return (frame.Metadata as BitmapMetadata)?.GetQuery("System.Photo.Orientation") is ushort held ? held : 0;
        }
        catch (Exception) { return 0; } // whether it is a picture at all is found out below
        finally { from.Position = start; }
    }

    /// <summary>The picture inside a raw file; the file around it knows how the camera was held.</summary>
    internal static BitmapSource DecodeInside(ReadOnlyMemory<byte> inside, int held)
    {
        var picture = Decode(new MemoryStream(inside.ToArray()), out bool told);
        if (told || held is not (3 or 6 or 8) || held != 3 && picture.PixelHeight > picture.PixelWidth) return picture; // stands upright already
        var turned = new TransformedBitmap(picture, new System.Windows.Media.RotateTransform(held switch { 3 => 180, 6 => 90, _ => 270 }));
        turned.Freeze();
        return turned;
    }

    internal static BitmapSource Decode(Stream from) => Decode(from, out _);

    private static BitmapSource Decode(Stream from, out bool told, int wide = 640)
    {
        int held = Held(from);
        told = held != 0;
        var image = new BitmapImage();
        image.BeginInit();
        image.Rotation = Turn(held);
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = wide;
        image.StreamSource = from;
        image.EndInit();
        image.Freeze();
        return image;
    }

    internal static (BitmapSource? Picture, string Text) Load(LostFile file, int wide = 640)
    {
        try
        {
            if (file.Kind == "photo" && file.Size < 80 << 20)
            {
                using var from = file.Open();
                var copy = new MemoryStream();
                from.CopyTo(copy);
                copy.Position = 0;
                try { return (Decode(copy, out _, wide), ""); }
                catch (Exception) when (file.Extension is "heic" or "heif" or "hif" or "avif")
                {
                    // Windows needs an extension for these, and without it an empty place looks as if the photo were lost.
                    var begin = copy.GetBuffer().AsSpan(0, (int)Math.Min(4096, copy.Length));
                    return (null, FileCheck.HeaderFits(file.Extension, begin) == true ? Loc.T("rec.preview.phone") : "");
                }
                catch (Exception) when (EmbeddedPicture.Expected(file.Extension))
                {
                    // Windows does not know this camera. The small picture inside would be faster every time, but it lies in
                    // front and looks perfect although the photo behind it is overwritten (41 of 44 tried), so it is only
                    // the second choice and says what it is.
                    var whole = copy.GetBuffer().AsMemory(0, (int)copy.Length);
                    return EmbeddedPicture.Find(whole) is { } inside ? (DecodeInside(inside, EmbeddedPicture.Held(whole.Span)), Loc.T("rec.preview.inside")) : (null, "");
                }
            }
            if (file.Extension is "txt" or "md" or "csv" or "log" or "json" or "xml" or "ini" or "srt" or "html" or "cs" or "py" or "js" or "yml" or "yaml" or "sql")
            {
                using var from = file.Open();
                var part = new byte[4096];
                int n = from.ReadAtLeast(part, part.Length, throwOnEndOfStream: false);
                using var reader = new StreamReader(new MemoryStream(part, 0, n), detectEncodingFromByteOrderMarks: true);
                string text = reader.ReadToEnd();
                return (null, text.Contains('\0') ? "" : text.Length > 1500 ? text[..1500] + "…" : text);
            }
        }
        catch (Exception) { /* a damaged file has no preview */ }
        return (null, "");
    }

    // ---- saving ----
    private void ChooseAndSave()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("rec.target"), InitialDirectory = SuggestedTarget() ?? "" };
        if (dialog.ShowDialog() == true) _ = SaveAsync(dialog.FolderName);
    }

    /// <summary>Where it went last time, otherwise the drive with the most room that is not the searched one.</summary>
    private string? SuggestedTarget()
    {
        if (_savedTo.Length > 0 && Directory.Exists(_savedTo)) return _savedTo;
        try { return DriveInfo.GetDrives().Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable && d.IsReady && !d.Name.Equals(Drive?.Root, StringComparison.OrdinalIgnoreCase)).MaxBy(d => d.AvailableFreeSpace)?.Name; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    internal async Task SaveAsync(string folder)
    {
        if (_recovery is null || _result is null || Running) return;
        var files = _result.Files.Where(f => f.Chosen).ToList();
        if (files.Count == 0) return;
        try
        {
            long need = files.Sum(f => f.Size);
            if (_recovery.Refuses(files, folder)) { Outcome = Loc.T("rec.sameDrive"); return; }
            if (FileRecovery.FreeSpace(folder) is { } free && free < need + (100 << 20)) { Outcome = Loc.F("rec.space", ValueFormatter.Bytes(need, C), ValueFormatter.Bytes(free, C)); return; }
            folder = FileRecovery.OwnFolder(folder, Loc.F("rec.folder.own", DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)));
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException) { Outcome = Loc.F("rec.failed", ex.Message); return; }
        using var source = new CancellationTokenSource();
        _run = source;
        _saving = true;
        Outcome = _savedTo = Left = "";
        Percent = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Changed();
        long last = 0;
        var recovery = _recovery;
        string damaged = Loc.T("rec.folder.damaged");
        var work = Task.Run(() => recovery.Restore(files, folder, keepFolders: true, (done, name) =>
        {
            long now = Environment.TickCount64;
            if (now - Interlocked.Read(ref last) < 100) return;
            Interlocked.Exchange(ref last, now);
            Ui(() => { if (!_saving) return; Percent = done * 100; Status = Loc.F("rec.saving", name); Left = LeftText(clock.Elapsed, done); });
        }, source.Token, damaged));
        _work = work;
        try
        {
            var r = await work;
            _savedTo = folder;
            Outcome = Loc.F("rec.saved", r.Written.ToString("N0", C), r.Complete.ToString("N0", C)) + (r.Written - r.Complete - r.Broken > 0 ? " " + Loc.F("rec.saved.unsure", r.Written - r.Complete - r.Broken) : "")
                + (r.Broken > 0 ? " " + Loc.F("rec.saved.broken", r.Broken, damaged) : "") + (r.Failed > 0 ? " " + Loc.F("rec.saved.failed", r.Failed, r.Errors.FirstOrDefault() ?? "") : "")
                + (r.TooLarge > 0 ? " " + Loc.F("rec.saved.large", r.TooLarge) : "") + (r.Stopped is { } why ? " " + Loc.F("rec.saved.stopped." + why, (files.Count - r.Written - r.Failed).ToString("N0", C)) : "");
            // What is saved is no longer selected: pressing "Save" again goes on with the rest.
            foreach (var f in r.Saved) Choose(f, false);
            foreach (var row in _rows) row.Refresh();
        }
        catch (Exception ex) { Outcome = Loc.F("rec.failed", ex.Message); }
        finally { _run = null; _saving = false; Status = Left = ""; Changed(); foreach (var row in _rows) row.Refresh(); }
    }

    /// <summary>Selects everything that can be saved (tests).</summary>
    internal void SelectAll() { Select(Shown, true); foreach (var r in _rows) r.Refresh(); }
    internal Task ShowAsync(string path) { _path = path; return FilterAsync(); }

    public override void OnLanguageChanged() { foreach (var o in OrderChoices) o.Refresh(); Status = Outcome = ""; if (!Running) _ = FilterAsync(); _ = CountKindsAsync(); base.OnLanguageChanged(); }

    public void Shutdown()
    {
        _run?.Cancel();
        try { _work.Wait(TimeSpan.FromSeconds(5)); } catch (AggregateException) { /* cancelled */ }
        _recovery?.Dispose();
    }
}
