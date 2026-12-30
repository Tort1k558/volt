using System.Windows.Controls;

namespace Volt.Desktop.Views;

public partial class DisksView : UserControl
{
    public DisksView()
    {
        InitializeComponent();
        // Tabs select the first drive by themselves only while they are seen; in a narrow window the page would stay empty after "Refresh".
        ((System.Collections.Specialized.INotifyCollectionChanged)Drives.Items).CollectionChanged += (_, _) =>
            Dispatcher.BeginInvoke(() => { if (Drives.SelectedIndex < 0 && Drives.Items.Count > 0) Drives.SelectedIndex = 0; });
    }
}
