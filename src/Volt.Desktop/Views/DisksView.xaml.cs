using System.Windows.Controls;

namespace Volt.Desktop.Views;

public partial class DisksView : UserControl
{
    public DisksView()
    {
        InitializeComponent();
        // Tabs select the first drive by themselves; the drop-down list of a narrow window does not, and after "Refresh" the page stayed empty.
        ((System.Collections.Specialized.INotifyCollectionChanged)Drives.Items).CollectionChanged += (_, _) =>
            Dispatcher.BeginInvoke(() => { if (Drives.SelectedIndex < 0 && Drives.Items.Count > 0) Drives.SelectedIndex = 0; });
    }
}
