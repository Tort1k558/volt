using System.Windows;
using Microsoft.Win32;

namespace Volt.Desktop.Services;

/// <summary>Switches the Fluent theme of WPF and Volt's own colour dictionary together.</summary>
public static class ThemeService
{
    private static ThemeChoice _choice;
    private static ResourceDictionary? _colors;
    private static bool _watching;

    public static bool IsDark { get; private set; }
    /// <summary>A contrast theme of Windows is on; it goes before the choice in Volt.</summary>
    public static bool Contrast { get; private set; }
    public static event Action? Changed;

    public static void Apply(ThemeChoice choice)
    {
        _choice = choice;
        Contrast = SystemParameters.HighContrast;
        bool dark = Contrast ? SystemColors.WindowColor is var w && w.R + w.G + w.B < 384 : choice switch
        {
            ThemeChoice.Dark => true,
            ThemeChoice.Light => false,
            _ => SystemUsesDarkTheme(),
        };
        IsDark = dark;
        var app = Application.Current;
        app.ThemeMode = dark ? ThemeMode.Dark : ThemeMode.Light;

        var dictionaries = app.Resources.MergedDictionaries;
        var old = _colors ?? dictionaries.FirstOrDefault(d => d.Source?.OriginalString.Contains("/Themes/Colors.", StringComparison.Ordinal) == true);
        var fresh = Contrast ? ContrastColors.Build() : new ResourceDictionary { Source = new Uri($"/Volt;component/Themes/Colors.{(dark ? "Dark" : "Light")}.xaml", UriKind.Relative) };
        if (old is null || !dictionaries.Contains(old)) dictionaries.Add(fresh);
        else dictionaries[dictionaries.IndexOf(old)] = fresh;
        _colors = fresh;
        Watch(app);
        Changed?.Invoke();
    }

    /// <summary>Windows switches between light, dark and contrast while Volt runs.</summary>
    private static void Watch(Application app)
    {
        if (_watching) return;
        _watching = true;
        SystemEvents.UserPreferenceChanged += (_, _) => app.Dispatcher.BeginInvoke(() =>
        {
            if (Contrast || SystemParameters.HighContrast || (_choice == ThemeChoice.System && SystemUsesDarkTheme() != IsDark)) Apply(_choice);
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    public static bool SystemUsesDarkTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
