using System.Text;
using System.Windows;
using Volt.Core.Analysis;
using Volt.Core.Localization;
using Volt.Core.Model;
using Volt.Desktop.Infrastructure;

namespace Volt.Desktop.Views;

/// <summary>Shows exactly what will leave the computer before a report is saved.</summary>
public partial class ExportPreviewWindow : Window
{
    private readonly SessionData _data;
    private readonly bool _html;

    public ExportPreviewWindow(SessionData data, bool html)
    {
        _data = data;
        _html = html;
        InitializeComponent();
        OpenAfterBox.Visibility = html ? Visibility.Visible : Visibility.Collapsed;
        Render();
    }

    public bool IncludeNote => IncludeNoteBox.IsChecked == true;
    public bool OpenAfterSave => OpenAfterBox.IsChecked == true;

    private void OnOptionChanged(object sender, RoutedEventArgs e) => Render();

    private void Render()
    {
        if (PreviewText is null) return;
        var culture = Loc.Instance.Localizer.Culture;
        var sb = new StringBuilder();
        var info = _data.Info;
        sb.AppendLine(Loc.F("export.format", _html ? "HTML" : "JSON"));
        sb.AppendLine();
        sb.AppendLine($"{Loc.T("report.name")}: {info.Name}");
        sb.AppendLine($"{Loc.T("report.started")}: {info.StartedUtc:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"{Loc.T("report.duration")}: {ValueFormatter.Duration(info.DurationMs)}");
        sb.AppendLine($"{Loc.T("report.note")}: {(IncludeNote ? (info.Note.Length > 0 ? info.Note : "—") : Loc.T("export.excluded"))}");
        int markers = _data.Events.Count(e => e.Kind == EventKind.Marker);
        if (markers > 0) sb.AppendLine(Loc.F("export.markers", markers, IncludeNote ? Loc.T("export.included") : Loc.T("export.excluded")));
        sb.AppendLine();
        if (info.Snapshot is { } s)
        {
            sb.AppendLine(Loc.T("report.conditions") + ":");
            sb.AppendLine($"  {s.Os.Name} {s.Os.DisplayVersion} ({s.Os.Build})");
            sb.AppendLine($"  {s.Cpu.Name}");
            sb.AppendLine($"  {s.Board.Manufacturer} {s.Board.Product}, BIOS {s.Board.BiosVersion}");
            foreach (var g in s.Gpus) sb.AppendLine($"  {g.Name}, {Loc.F("report.gpu.driver", g.DriverVersion, g.DriverDate)}");
            foreach (var m in s.RamModules) sb.AppendLine($"  {m.Slot}: {m.Manufacturer} {m.PartNumber}");
            foreach (var d in s.Disks) sb.AppendLine($"  {d.Model}");
            sb.AppendLine($"  {Loc.T("report.powerplan")}: {s.Conditions.PowerPlan}");
            sb.AppendLine();
        }
        sb.AppendLine(Loc.F("export.counts", _data.Devices.Count, _data.Series.Count, _data.FrameOffsetsMs.Length, _data.Events.Count(e => e.Kind != EventKind.Marker)));
        double coverage = Aggregator.FrameCoverage(_data.FrameOffsetsMs, TimeRange.Whole(_data), info.PeriodMs);
        sb.AppendLine($"{Loc.T("report.coverage")}: {(coverage * 100).ToString("0.0", culture)} %");
        sb.AppendLine();
        sb.AppendLine(Loc.T("report.privacy"));
        sb.AppendLine(Loc.T("export.noNetwork"));
        PreviewText.Text = sb.ToString();
    }

    private void OnSave(object sender, RoutedEventArgs e) => DialogResult = true;
}
