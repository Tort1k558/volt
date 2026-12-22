using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using Volt.Core.Localization;
using Volt.Desktop.Infrastructure;
using Volt.Windows.Inventory;

namespace Volt.Desktop.ViewModels;

/// <summary>A line of the folder tree: a folder, a file or the sum of everything too small to list (Node is null).</summary>
public sealed class SpaceTreeRow(SpaceNode? node, SpaceNode owner, long bytes, int depth, bool flat = false) : ObservableObject
{
    private bool _expanded;
    public SpaceNode? Node => node;
    public SpaceNode Owner => owner;
    public int Depth => depth;
    public Thickness Indent => new(depth * 20, 0, 0, 0);
    public bool CanExpand => !flat && node is { Folder: true } && node.Bytes > 0;
    public bool Expanded { get => _expanded; set { if (Set(ref _expanded, value)) Raise(nameof(Chevron)); } }
    public string Chevron => !CanExpand ? "" : Expanded ? "\uE70D" : "\uE76C";
    public string Glyph => node is null ? "\uE712" : node.Folder ? "\uE8B7" : "\uE8A5";
    public string Name => node?.Name ?? Loc.T("space.rest");
    public string FullPath => node?.Path ?? owner.Path;
    public bool ShowPath => flat;
    public bool IsRest => node is null;
    public string Size => bytes == 0 ? "0" : ValueFormatter.Bytes(bytes, Loc.Instance.Localizer.Culture);
    /// <summary>Share of the folder that contains this line.</summary>
    public double Share => owner.Bytes > 0 ? 100d * bytes / owner.Bytes : 0;
    public string ShareText => $"{Share:0} %";
    public string Files => node is { Folder: true } ? node.Files.ToString("N0", Loc.Instance.Localizer.Culture) : "";
    public string Date => node?.ActivityUtc?.ToLocalTime().ToString("d", Loc.Instance.Localizer.Culture) ?? "";
    public string AccessibleName => $"{Name}, {Size}, {ShareText}";
}

/// <summary>Disk map: scans a drive or folder and shows it as a tree next to nested tiles.</summary>
public sealed class SpaceMapPanel : ObservableObject
{
    private static readonly int[] Sizes = [1, 100, 500, 1024, 5120], Ages = [30, 90, 180, 365];
    private const int MaxChildren = 300;
    private CancellationTokenSource? _scan;
    private SpaceReport? _report;
    private SpaceProgress? _progress;
    private SpaceNode? _current;
    private int _mode, _size = 1, _age = 2;
    private string _message = "", _root = Path.GetPathRoot(Environment.SystemDirectory)!;
    private SpaceTreeRow? _selected;

    public SpaceMapPanel()
    {
        PickCommand = new RelayCommand(Pick, () => !Busy);
        ScanCommand = new RelayCommand(() => _ = ScanAsync(), () => !Busy);
        CancelCommand = new RelayCommand(() => _scan?.Cancel(), () => Busy);
        RevealCommand = new RelayCommand(Reveal, () => Selected is not null);
        OpenCommand = new RelayCommand(p => Open(p as SpaceNode ?? (p as SpaceTreeRow ?? Selected)?.Node), _ => _report is not null);
        UpCommand = new RelayCommand(() => Open(Current?.Parent), () => Mode == 0 && Current?.Parent is not null);
        ToggleCommand = new RelayCommand(p => { if ((p as SpaceTreeRow ?? Selected) is { } row) Toggle(row); });
        ShowCommand = new RelayCommand(p => { if (p is SpaceNode node) Show(node); });
        FindCommand = new RelayCommand(() => { if (Selected?.Node is { } node) { Mode = 0; Open(node.Parent); Show(node); } }, () => Mode != 0 && Selected is not null);
    }

    public RelayCommand PickCommand { get; }
    public RelayCommand ScanCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand RevealCommand { get; }
    public RelayCommand OpenCommand { get; }
    public RelayCommand UpCommand { get; }
    public RelayCommand ToggleCommand { get; }
    public RelayCommand ShowCommand { get; }
    public RelayCommand FindCommand { get; }

    public IReadOnlyList<string> Drives { get; } = DriveInfo.GetDrives()
        .Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable && d.IsReady).Select(d => d.Name).ToList();
    public string? SelectedDrive
    {
        get => Drives.FirstOrDefault(d => d.Equals(Root, StringComparison.OrdinalIgnoreCase));
        set { if (value is not null) Root = value; }
    }
    public string Root
    {
        get => _root;
        set
        {
            if (Busy || !Set(ref _root, value)) return;
            Raise(nameof(SelectedDrive));
            _progress = null;
            _report = null;
            _message = "";
            Current = null;
            Fill();
        }
    }

    public bool Busy => _scan is not null;
    public bool Idle => !Busy;
    public bool HasReport => _report is not null;
    /// <summary>0 = folders as a tree, 1 = largest files, 2 = not used for a long time.</summary>
    public int Mode { get => _mode; set { if (value is >= 0 and <= 2 && Set(ref _mode, value)) { Raise(nameof(IsTree)); Raise(nameof(IsUnused)); Fill(); } } }
    public bool IsTree => Mode == 0;
    public bool IsUnused => Mode == 2;
    public int SizeIndex { get => _size; set { if (value >= 0 && value < Sizes.Length && Set(ref _size, value)) Fill(); } }
    public int AgeIndex { get => _age; set { if (value >= 0 && value < Ages.Length && Set(ref _age, value)) Fill(); } }
    public string[] SizeChoices => Sizes.Select(x => Loc.F("space.from", ValueFormatter.Bytes(x * DiskUsage.MiB, Loc.Instance.Localizer.Culture))).ToArray();
    public string[] AgeChoices => Ages.Select(d => Loc.F("space.older", d)).ToArray();

    public SpaceNode? Current { get => _current; private set { if (Set(ref _current, value)) { Raise(nameof(Crumbs)); Raise(nameof(CurrentSize)); } } }
    public string CurrentSize => Current is { Bytes: > 0 } c ? ValueFormatter.Bytes(c.Bytes, Loc.Instance.Localizer.Culture) : "";
    public IReadOnlyList<SpaceNode> Crumbs
    {
        get
        {
            var list = new List<SpaceNode>();
            for (var node = Current; node is not null; node = node.Parent) list.Insert(0, node);
            return list;
        }
    }
    public ObservableCollection<SpaceTreeRow> Rows { get; private set; } = [];
    public SpaceTreeRow? Selected
    {
        get => _selected;
        set { if (Set(ref _selected, value)) { Raise(nameof(SelectedNode)); CommandManager.InvalidateRequerySuggested(); } }
    }
    public SpaceNode? SelectedNode => Selected?.Node;
    public string Summary => _message.Length > 0 ? _message : _progress is null ? Loc.T("space.startHint") :
        Loc.F("space.progress", _progress.Files, _progress.Bytes == 0 ? "0" : ValueFormatter.Bytes(_progress.Bytes, Loc.Instance.Localizer.Culture), _progress.Skipped);
    public string Results => _report is null || IsTree ? "" : Rows.Count == 0 ? Loc.T("space.empty") :
        Loc.F("space.found", Rows.Count, ValueFormatter.Bytes(Rows.Sum(r => r.Node!.Bytes), Loc.Instance.Localizer.Culture));

    private void Fill()
    {
        Selected = null;
        if (_report is null) Rows = [];
        else if (IsTree)
        {
            Current ??= _report.Root;
            Rows = new(ChildRows(Current, 0));
        }
        else
        {
            long min = Sizes[SizeIndex] * DiskUsage.MiB;
            var nodes = Mode == 1 ? _report.LargestFiles(min) : _report.Unused(Ages[AgeIndex], min);
            Rows = new(nodes.Select(n => new SpaceTreeRow(n, _report.Root, n.Bytes, 0, flat: true)));
        }
        foreach (string p in new[] { nameof(Rows), nameof(Results), nameof(Summary), nameof(HasReport) }) Raise(p);
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>Lines of one folder. Whatever is not listed is summed in the last line, so the lines always add up to the folder.</summary>
    private IEnumerable<SpaceTreeRow> ChildRows(SpaceNode folder, int depth)
    {
        // The largest entries of any folder are always visible; after them only those of at least 0.2 % of the folder.
        long shown = 0;
        foreach (var child in folder.Children.TakeWhile((c, i) => i < 15 || c.Bytes >= folder.Bytes / 500).Take(MaxChildren))
        {
            shown += child.Bytes;
            yield return new SpaceTreeRow(child, folder, child.Bytes, depth);
        }
        if (folder.Bytes - shown > 0) yield return new SpaceTreeRow(null, folder, folder.Bytes - shown, depth);
    }

    public void Toggle(SpaceTreeRow row)
    {
        if (!row.CanExpand || !IsTree) return;
        int index = Rows.IndexOf(row);
        if (index < 0) return;
        if (row.Expanded)
        {
            while (index + 1 < Rows.Count && Rows[index + 1].Depth > row.Depth) Rows.RemoveAt(index + 1);
            row.Expanded = false;
        }
        else
        {
            foreach (var child in ChildRows(row.Node!, row.Depth + 1)) Rows.Insert(++index, child);
            row.Expanded = true;
        }
    }

    private void Open(SpaceNode? node)
    {
        if (node is not { Folder: true } || _report is null) return;
        Current = node;
        if (_mode != 0) { Mode = 0; return; }
        Fill();
    }

    /// <summary>Selects an item inside the current folder and opens the branches above it.</summary>
    private void Show(SpaceNode node)
    {
        if (!IsTree) return;
        var path = new Stack<SpaceNode>();
        var step = node;
        for (; step is not null && step != Current; step = step.Parent) path.Push(step);
        if (step is null) return;
        SpaceTreeRow? row = null;
        while (path.Count > 0)
        {
            var next = path.Pop();
            var found = Rows.FirstOrDefault(r => r.Node == next);
            if (found is null) break; // part of "everything smaller"
            row = found;
            if (path.Count > 0 && !row.Expanded) Toggle(row);
        }
        if (row is not null) Selected = row;
    }

    private void Pick()
    {
        var dialog = new OpenFolderDialog { Title = Loc.T("space.pick") };
        if (dialog.ShowDialog() == true) { Root = dialog.FolderName; _ = ScanAsync(); }
    }

    private void Reveal()
    {
        if (Selected is not { } row) return;
        try
        {
            if (!File.Exists(row.FullPath) && !Directory.Exists(row.FullPath)) throw new FileNotFoundException();
            Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
                $"/select,\"{row.FullPath}\"") { UseShellExecute = false });
        }
        catch (Exception ex) { _message = Loc.F("opt.failed", ex.Message); Raise(nameof(Summary)); }
    }

    /// <summary>Scans a path and opens it in the tree (used by the helper's "Show on map").</summary>
    public void ScanPath(string path)
    {
        if (Busy) return;
        Mode = 0;
        Root = path;
        _ = ScanAsync();
    }

    public async Task ScanAsync()
    {
        if (Busy) return;
        if (!Path.IsPathFullyQualified(Root) || Root.StartsWith(@"\\", StringComparison.Ordinal))
        {
            _message = Loc.T("space.invalid");
            Raise(nameof(Summary));
            return;
        }
        using var source = new CancellationTokenSource();
        _scan = source;
        string path = Root;
        _message = "";
        _report = null;
        Current = null;
        _progress = new(0, 0, 0);
        Fill();
        UpdateBusy();
        var progress = new Progress<SpaceProgress>(p =>
        {
            if (_scan != source) return;
            _progress = p;
            Raise(nameof(Summary));
        });
        try
        {
            _report = await Task.Run(() => DiskUsage.Scan(path, source.Token, progress));
            _progress = _report.Totals;
        }
        catch (OperationCanceledException) { _message = Loc.T("space.cancelled"); }
        catch (Exception ex) { _message = Loc.F("opt.failed", ex.Message); }
        finally
        {
            _scan = null;
            Fill();
            UpdateBusy();
        }
    }

    private void UpdateBusy()
    {
        Raise(nameof(Busy));
        Raise(nameof(Idle));
        CommandManager.InvalidateRequerySuggested();
    }

    public void RefreshTexts() { Fill(); RaiseAll(); }
}
