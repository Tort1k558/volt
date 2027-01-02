using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Volt.Desktop.Views;

public partial class AnswerView : UserControl
{
    public AnswerView() => InitializeComponent();

    /// <summary>What has just been asked for must not open below the edge.</summary>
    private void OnMore(object sender, RoutedEventArgs e) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => BringIntoView());

    /// <summary>Tells a screen reader that there is an answer, and what it says.</summary>
    public void Tell(string spoken) => (UIElementAutomationPeer.FromElement(AnswerTitle) ?? UIElementAutomationPeer.CreatePeerForElement(AnswerTitle))?.RaiseNotificationEvent(
        AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.MostRecent, spoken, "answer");
}
