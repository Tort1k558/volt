using System.Windows;
using System.Windows.Controls;

namespace Volt.Desktop.Views;

public partial class SensorsView : UserControl
{
    public SensorsView()
    {
        InitializeComponent();
    }

    protected override Size MeasureOverride(Size constraint)
    {
        UpdateColumns(constraint.Width);
        return base.MeasureOverride(constraint);
    }

    private void OnStatsChanged(object sender, RoutedEventArgs e) => UpdateColumns(ActualWidth);

    private void UpdateColumns(double width)
    {
        if (TrendColumn is null) return;
        TrendColumn.Visibility = width >= (Stats.IsChecked == true ? 940 : 680)
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnChartsChanged(object sender, RoutedEventArgs e)
    {
        if (ChartRow is null) return;
        bool expanded = sender is System.Windows.Controls.Primitives.ToggleButton { IsChecked: true };
        ChartRow.MinHeight = expanded ? 80 : 0;
        ChartRow.Height = expanded ? new GridLength(2, GridUnitType.Star) : new GridLength(0);
    }
}
