using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using Volt.Bench;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.Services;

namespace Volt.Desktop.ViewModels;

public sealed class CommunityRow : SpokenItem
{
    public int Rank { get; init; }
    public string Cpu { get; init; } = "";
    public string Gpu { get; init; } = "";
    public string Memory { get; init; } = "";
    public string Overall { get; init; } = "";
    public string CpuScore { get; init; } = "";
    public string MemoryScore { get; init; } = "";
    public string GpuScore { get; init; } = "";
    public bool IsMine { get; init; }
}

/// <summary>
/// Compares the latest benchmark with results that people published in the repository (community/results.json).
/// Downloading the table and sharing a result both happen only on a button press; sharing opens a pre-filled GitHub
/// issue in the browser that the user reviews and submits — Volt sends nothing itself.
/// </summary>
public sealed class CommunityPanel : ObservableObject
{
    private readonly BenchmarkViewModel _owner;
    private string _status = "";
    private bool _busy;

    public CommunityPanel(BenchmarkViewModel owner)
    {
        _owner = owner;
        LoadCommand = new RelayCommand(() => _ = LoadAsync(), () => !_busy);
        ShareCommand = new RelayCommand(Share, () => _owner.Report is { Cancelled: false });
    }

    public ObservableCollection<CommunityRow> Rows { get; } = [];
    public RelayCommand LoadCommand { get; }
    public RelayCommand ShareCommand { get; }
    public string Status { get => _status; private set => Set(ref _status, value); }

    private static string S(double? v) => v is { } x && double.IsFinite(x) ? x.ToString("0", CultureInfo.InvariantCulture) : "—";

    private OnlineService.CommunityResult? Mine()
    {
        var r = _owner.Report;
        if (r is null) return null;
        var snap = r.Snapshot;
        var result = new OnlineService.CommunityResult
        {
            Cpu = snap?.Cpu.Name ?? "",
            Gpu = snap?.LargestGpu()?.Name ?? "",
            Memory = snap is null ? "" : $"{snap.RamTotalBytes >> 30} GB, {snap.RamModules.Select(m => m.ConfiguredSpeed).DefaultIfEmpty(0).Max()} MT/s",
            Method = r.MethodVersion,
            Submitted = r.StartedUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        };
        void Add(string key, double? v) { if (v is { } x && double.IsFinite(x)) result.Scores[key] = Math.Round(x); }
        Add("overall", r.Scores.Overall); Add("cpu", r.Scores.Cpu); Add("cpux", r.Scores.CpuExtended);
        Add("memory", r.Scores.Memory); Add("cache", r.Scores.Cache); Add("gpu", r.Scores.Gpu);
        foreach (var t in r.Results.Where(t => t.Error is null && double.IsFinite(t.Median))) result.Tests[t.Id] = Math.Round(t.Median, 3);
        return result;
    }

    private async Task LoadAsync()
    {
        _busy = true;
        Status = Loc.T("community.loading");
        try
        {
            var list = await OnlineService.CommunityAsync();
            var mine = Mine();
            var all = list.Where(c => c.Method == BenchRunner.MethodVersion).Select(c => (c, false)).ToList();
            if (mine is not null) all.Add((mine, true));
            var sorted = all.OrderByDescending(x => x.Item1.Scores.TryGetValue("overall", out double o) ? o : 0).ToList();
            Rows.Clear();
            for (int i = 0; i < sorted.Count; i++)
            {
                var (c, isMine) = sorted[i];
                double? Get(string k) => c.Scores.TryGetValue(k, out double v) ? v : null;
                Rows.Add(new CommunityRow
                {
                    Rank = i + 1, Cpu = c.Cpu + (isMine ? "  ← " + Loc.T("community.you") : ""), Gpu = c.Gpu, Memory = c.Memory,
                    Overall = S(Get("overall")), CpuScore = S(Get("cpu")), MemoryScore = S(Get("memory")), GpuScore = S(Get("gpu")), IsMine = isMine,
                });
            }
            Status = Loc.F("community.loaded", list.Count, BenchRunner.MethodVersion) + (mine is null ? " " + Loc.T("community.runFirst") : Hindered(_owner.Report) is { Length: > 0 } why ? " " + why : "");
        }
        catch (Exception ex)
        {
            Status = Loc.F("community.failed", ErrorText.Of(ex));
        }
        finally
        {
            _busy = false;
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>The others were asked to measure a calm PC on mains power. A result that was held back does not show what this PC can do.</summary>
    internal static string Hindered(BenchReport? r) => r?.Snapshot?.Conditions.OnAcPower == false ? Loc.T("community.battery")
        : r?.Circumstances is { } c && (c.BackgroundCpu >= 10 || c.CpuMax >= c.CpuLimit - 2) ? Loc.T("community.hindered") : "";

    private void Share()
    {
        var mine = Mine();
        if (mine is null) return;
        string json = JsonSerializer.Serialize(mine, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        string held = Hindered(_owner.Report);
        if (MessageBox.Show((held.Length > 0 ? held + "\n\n" : "") + Loc.F("community.shareConfirm", json), "Volt", MessageBoxButton.OKCancel, MessageBoxImage.Information) != MessageBoxResult.OK) return;
        try { Clipboard.SetText(json); } catch (Exception) { /* clipboard busy */ }
        string title = Uri.EscapeDataString($"Benchmark result: {mine.Cpu} / {mine.Gpu}");
        string body = Uri.EscapeDataString("Result from Volt (method v" + mine.Method + "):\n\n```json\n" + json + "\n```\n");
        Process.Start(new ProcessStartInfo($"https://github.com/{OnlineService.Repository}/issues/new?labels=benchmark-result&title={title}&body={body}") { UseShellExecute = true });
        Status = Loc.T("community.shared");
    }
}
