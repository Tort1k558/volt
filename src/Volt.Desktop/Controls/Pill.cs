using System.Windows;
using System.Windows.Controls;

namespace Volt.Desktop.Controls;

/// <summary>Status label in a rounded coloured capsule. Kind: ok, warn, bad, info or none (neutral).</summary>
public sealed class Pill : Control
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(Pill), new PropertyMetadata(""));
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(nameof(Kind), typeof(string), typeof(Pill), new PropertyMetadata("none"));

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public string Kind { get => (string)GetValue(KindProperty); set => SetValue(KindProperty, value); }
}
