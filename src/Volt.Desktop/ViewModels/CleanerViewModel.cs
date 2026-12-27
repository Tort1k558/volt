using System.Collections.ObjectModel;
using System.Windows;
using Volt.Core.Localization;
using Volt.Desktop.Infrastructure;
using Volt.Windows.Cleanup;

namespace Volt.Desktop.ViewModels;

public sealed class CleanRow : ObservableObject
{
    private bool _selected;
    private long _bytes;
    private int _files;
    private string _blocked = "";

    public CleanRow(CleanCategory category)
    {
        Category = category;
        _selected = category.DefaultOn;
    }

    public CleanCategory Category { get; }
    public string Name => Loc.T("clean.cat." + Category.Id);
    public string Description => Loc.T("clean.cat." + Category.Id + ".desc");
    public bool Selected { get => _selected; set => Set(ref _selected, value); }
    public long Bytes { get => _bytes; set { if (Set(ref _bytes, value)) { Raise(nameof(SizeText)); Raise(nameof(SizeShort)); } } }
    public int Files { get => _files; set { if (Set(ref _files, value)) { Raise(nameof(SizeText)); Raise(nameof(SizeShort)); Raise(nameof(FilesText)); } } }
    public string SizeShort => Files == 0 && Bytes == 0 ? "—" : Bytes > 0 ? ValueFormatter.Bytes(Bytes, Loc.Instance.Localizer.Culture) : "0 KB";
    public string FilesText => Files == 0 ? "" : Loc.F("clean.files", Files);
    public string SizeText => Files == 0 && Bytes == 0 ? "—"
        : $"{(Bytes > 0 ? ValueFormatter.Bytes(Bytes, Loc.Instance.Localizer.Culture) : "0 KB")} · {Loc.F("clean.files", Files)}";
    public string Blocked { get => _blocked; set { if (Set(ref _blocked, value)) Raise(nameof(IsBlocked)); } }
    public bool IsBlocked => _blocked.Length > 0;
    private string _open = "";
    /// <summary>Which programs are open and therefore left out, although the rest of the category can be cleaned.</summary>
    public string Open { get => _open; set { if (Set(ref _open, value)) Raise(nameof(HasOpen)); } }
    public bool HasOpen => _open.Length > 0;
    private string _largest = "";
    /// <summary>"Largest: folder 4.3 GB, …" — what the category consists of.</summary>
    public string Largest { get => _largest; set { if (Set(ref _largest, value)) Raise(nameof(HasLargest)); } }
    public bool HasLargest => _largest.Length > 0;
    /// <summary>Size relative to the biggest category, 0..100, for the row's bar.</summary>
    private double _share;
    public double Share { get => _share; set => Set(ref _share, value); }
    public string Glyph => Category.Id switch
    {
        "usertemp" or "wintemp" => "\uE8B7", "wer" or "crashdumps" => "\uE7BA", "thumbs" => "\uEB9F", "browsers" => "\uE774",
        "shadercache" => "\uE7F4", "winupdate" => "\uE895", "recyclebin" => "\uE74D", _ => "\uE8B7",
    };
    public void Refresh() { Raise(nameof(Name)); Raise(nameof(Description)); Raise(nameof(SizeText)); }
}

/// <summary>Safe cleanup of temporary files and caches, always analysed and shown before anything is deleted.</summary>
public sealed class CleanerViewModel : PageViewModel
{
    private bool _busy, _analyzed;
    private string _status = "";

    public CleanerViewModel(MainViewModel main) : base(main)
    {
        foreach (var c in SystemCleaner.DefaultCategories()) Rows.Add(new CleanRow(c));
        AnalyzeCommand = new RelayCommand(() => _ = AnalyzeAsync(), () => !Busy);
        StopCommand = new RelayCommand(() => _stop?.Cancel(), () => _stop is { IsCancellationRequested: false });
        CleanCommand = new RelayCommand(() => _ = CleanAsync(), () => !Busy && _analyzed && Rows.Any(r => r.Selected && !r.IsBlocked && r.Files > 0));
    }

    public ObservableCollection<CleanRow> Rows { get; } = [];
    public RelayCommand AnalyzeCommand { get; }
    public RelayCommand CleanCommand { get; }
    public RelayCommand StopCommand { get; }
    private CancellationTokenSource? _stop;
    private double _percent;
    /// <summary>Files are being deleted; looking for them takes a moment only and needs no way out.</summary>
    public bool Cleaning => _stop is not null;
    public bool NotCleaning => _stop is null;
    public bool Looking => Busy && _stop is null;
    public double Percent { get => _percent; private set => Set(ref _percent, value); }
    public bool Busy { get => _busy; private set { if (Set(ref _busy, value)) Raise(nameof(Looking)); } }
    public string Status { get => _status; private set => Set(ref _status, value); }
    private string _total = "—";
    public string TotalText { get => _total; private set => Set(ref _total, value); }
    public ObservableCollection<Volt.Desktop.Controls.ShareSegment> Segments { get; } = [];
    public string SelectedTotal => ValueFormatter.Bytes(Rows.Where(r => r.Selected && !r.IsBlocked).Sum(r => r.Bytes), Loc.Instance.Localizer.Culture);

    public override void OnShown()
    {
        if (!_analyzed && !Busy) _ = AnalyzeAsync();
    }

    private static string Names(IEnumerable<string> processes) => string.Join(", ", processes.Select(p => p switch
    {
        "chrome" => "Google Chrome", "msedge" => "Microsoft Edge", "brave" => "Brave", "browser" => "Yandex Browser",
        "vivaldi" => "Vivaldi", "opera" => "Opera", "firefox" => "Firefox", _ => p,
    }));

    private async Task AnalyzeAsync()
    {
        Busy = true;
        Status = Loc.T("clean.analyzing");
        try
        {
            bool elevated = Services.Elevated;
            var estimates = await Task.Run(() => SystemCleaner.Analyze(Rows.Select(r => r.Category).ToList(), elevated));
            foreach (var e in estimates)
            {
                var row = Rows.First(r => r.Category.Id == e.Category.Id);
                row.Bytes = e.Bytes;
                row.Files = e.Files;
                var culture = Loc.Instance.Localizer.Culture;
                // Only worth showing when a category spans several folders and is big enough to matter.
                row.Largest = e.Bytes >= 100L << 20 && e.Largest.Count > 1
                    ? Loc.F("clean.largest", string.Join(", ", e.Largest.Where(x => x.Bytes >= e.Bytes / 50).Take(4)
                        .Select(x => $"{(x.Name.Length == 0 ? Loc.T("clean.rootFiles") : x.Name)} {ValueFormatter.Bytes(x.Bytes, culture)}")))
                    : "";
                row.Blocked = e.Blocked switch
                {
                    null => "",
                    "admin" => Loc.T("clean.blocked.admin"),
                    "restart" => Loc.T("clean.blocked.restart"),
                    var s when s.StartsWith("running:", StringComparison.Ordinal) => Loc.F("clean.blocked.running", Names(s[8..].Split(','))),
                    var s => s,
                };
                row.Open = e.Running.Count > 0 ? Loc.F("clean.open", Names(e.Running)) : "";
                // A category that cannot be cleaned now is not shown as selected.
                if (row.IsBlocked) row.Selected = false;
            }
            _analyzed = true;
            long total = Rows.Where(r => !r.IsBlocked).Sum(r => r.Bytes);
            long biggest = Math.Max(1, Rows.Max(r => r.Bytes));
            foreach (var r in Rows) r.Share = r.Bytes * 100.0 / biggest;
            TotalText = ValueFormatter.Bytes(total, Loc.Instance.Localizer.Culture);
            Segments.Clear();
            string[] colors = ["Line0Brush", "Line1Brush", "Line2Brush", "Line3Brush", "WarningBrush"];
            int k = 0;
            foreach (var r in Rows.Where(r => r.Bytes > 0 && !r.IsBlocked).OrderByDescending(r => r.Bytes).Take(5))
                Segments.Add(new Volt.Desktop.Controls.ShareSegment(r.Name, total == 0 ? 0 : r.Bytes / (double)total, colors[k++]));
            long rest = total - Segments.Sum(s => (long)(s.Share * total));
            if (rest > total / 100) Segments.Add(new Volt.Desktop.Controls.ShareSegment(Loc.T("clean.other"), rest / (double)total, "MutedTextBrush"));
            Status = ""; // the large number above says it
        }
        catch (Exception ex)
        {
            Status = Loc.F("clean.failed", ex.Message);
        }
        finally
        {
            Busy = false;
            Raise(nameof(SelectedTotal));
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }

    private async Task CleanAsync()
    {
        var chosen = Rows.Where(r => r.Selected && !r.IsBlocked && r.Files > 0).ToList();
        string list = string.Join("\n", chosen.Select(r => $"• {r.Name} — {r.SizeText}"));
        if (MessageBox.Show(Loc.F("clean.confirm", list), "Volt", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        _stop = new CancellationTokenSource();
        Percent = 0;
        Busy = true;
        Changed();
        Status = Loc.T("clean.cleaning");
        int all = Math.Max(1, chosen.Sum(r => r.Files));
        var culture = Loc.Instance.Localizer.Culture;
        var progress = new Progress<int>(n =>
        {
            if (_stop is null) return; // a late report after the end
            Percent = Math.Min(100, n * 100.0 / all);
            Status = Loc.F("clean.progress", Math.Min(n, all).ToString("N0", culture), all.ToString("N0", culture));
        });
        try
        {
            var token = _stop.Token;
            var result = await Task.Run(() => SystemCleaner.Clean(chosen.Select(r => r.Category).ToList(), token, progress));
            Status = Loc.F(result.Stopped ? "clean.stopped" : "clean.done", ValueFormatter.Bytes(result.FreedBytes, Loc.Instance.Localizer.Culture), result.Deleted, result.Skipped);
            Main.ShowBanner(Status);
        }
        catch (Exception ex)
        {
            Status = Loc.F("clean.failed", ex.Message);
        }
        finally
        {
            _stop.Dispose();
            _stop = null;
            Busy = false;
            Changed();
        }
        string done = Status;
        await AnalyzeAsync();
        Status = done;
    }

    private void Changed()
    {
        foreach (string n in new[] { nameof(Cleaning), nameof(NotCleaning), nameof(Looking) }) Raise(n);
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    public void OnSelectionChanged() => Raise(nameof(SelectedTotal));

    public override void OnLanguageChanged()
    {
        foreach (var r in Rows) r.Refresh();
        base.OnLanguageChanged();
    }
}
