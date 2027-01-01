using System.ComponentModel;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Threading;
using Volt.Desktop.ViewModels;

namespace Volt.Desktop.Views;

public partial class OverviewView : UserControl
{
    private TroubleViewModel? _trouble;

    public OverviewView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => (DataContext as OverviewViewModel)?.UpdateLayout(e.NewSize.Width);
        DataContextChanged += (_, _) => { (DataContext as OverviewViewModel)?.UpdateLayout(ActualWidth); Listen(); };
        Loaded += (_, _) => Listen();
        Unloaded += (_, _) => { if (_trouble is not null) _trouble.PropertyChanged -= OnTrouble; _trouble = null; };
    }

    private void Listen()
    {
        if (_trouble is not null) _trouble.PropertyChanged -= OnTrouble;
        _trouble = (DataContext as OverviewViewModel)?.Main.Trouble;
        if (_trouble is not null) _trouble.PropertyChanged += OnTrouble;
    }

    /// <summary>What has just been asked for must not open below the edge.</summary>
    private void OnMore(object sender, System.Windows.RoutedEventArgs e) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => AnswerCard.BringIntoView());

    /// <summary>In a small window the answer appears below the edge, and a screen reader would not know that there is one.</summary>
    private void OnTrouble(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(TroubleViewModel.Answer) || _trouble is not { HasAnswer: true } trouble) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (!trouble.HasAnswer) return;
            AnswerCard.BringIntoView();
            (UIElementAutomationPeer.FromElement(AnswerTitle) ?? UIElementAutomationPeer.CreatePeerForElement(AnswerTitle))?.RaiseNotificationEvent(
                AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.MostRecent, trouble.Answer.Spoken, "answer");
        });
    }
}
