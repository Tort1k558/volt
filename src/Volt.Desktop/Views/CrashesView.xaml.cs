using System.Windows.Controls;

namespace Volt.Desktop.Views;

public partial class CrashesView : UserControl
{
    public CrashesView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is ViewModels.CrashesViewModel old) old.Wanted = null;
            if (e.NewValue is ViewModels.CrashesViewModel vm) vm.Wanted = Show;
        };
    }

    private void Show(string target) => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => (target == "plan" ? PlanCard : ProgramsCard).BringIntoView());
}
