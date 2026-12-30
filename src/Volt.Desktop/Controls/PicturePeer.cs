using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;

namespace Volt.Desktop.Controls;

/// <summary>Makes a drawn chart known to screen readers. Without it the keyboard stands on something that does not exist for them.</summary>
internal sealed class PicturePeer(FrameworkElement owner, Func<string> name, Func<string>? value = null) : FrameworkElementAutomationPeer(owner), IValueProvider
{
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Image;
    protected override string GetClassNameCore() => Owner.GetType().Name;
    protected override string GetNameCore() => base.GetNameCore() is { Length: > 0 } given ? given : name();
    protected override bool IsControlElementCore() => true;
    protected override bool IsContentElementCore() => true;
    public override object GetPattern(PatternInterface pattern) => pattern == PatternInterface.Value && value is not null ? this : base.GetPattern(pattern);

    public bool IsReadOnly => true;
    public string Value => value?.Invoke() ?? "";
    public void SetValue(string value) => throw new InvalidOperationException();
}
