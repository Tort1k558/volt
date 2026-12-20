using System.Windows.Controls;
using Volt.Desktop.ViewModels;

namespace Volt.Desktop.Views;

public partial class SystemView : UserControl
{
    public SystemView()
    {
        InitializeComponent();
        Page.SizeChanged += (_, e) =>
        {
            if (DataContext is SystemViewModel vm) vm.LiveColumns = Math.Clamp((int)(e.NewSize.Width / 175), 1, 3);
        };
        SectionList.SelectionChanged += (_, _) => Page.ScrollToTop();
    }
}
