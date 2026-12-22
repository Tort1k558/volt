using System.Windows.Controls;
using System.Windows.Input;
using Volt.Desktop.ViewModels;

namespace Volt.Desktop.Views;

public partial class SpaceView : UserControl
{
    public SpaceView() => InitializeComponent();

    private SpaceMapPanel? Map => (DataContext as SpaceViewModel)?.Map;

    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBoxItem { DataContext: SpaceTreeRow row } && Map is { } map)
        {
            if (map.IsTree) map.OpenCommand.Execute(row);
            else map.FindCommand.Execute(null);
        }
    }

    /// <summary>Tree keys: right opens a branch, left closes it, Enter goes into the folder, Backspace goes up.</summary>
    private void OnTreeKey(object sender, KeyEventArgs e)
    {
        if (Map is not { } map) return;
        var row = map.Selected;
        switch (e.Key)
        {
            case Key.Right when row is { CanExpand: true, Expanded: false }: map.Toggle(row); break;
            case Key.Left when row is { Expanded: true }: map.Toggle(row); break;
            case Key.Enter when row is not null: map.OpenCommand.Execute(row); break;
            case Key.Back when map.UpCommand.CanExecute(null): map.UpCommand.Execute(null); break;
            default: return;
        }
        e.Handled = true;
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: { } item } list) list.ScrollIntoView(item);
    }
}
