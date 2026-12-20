using System.Windows;
using Microsoft.Win32;

namespace Volt.Desktop.Services;

/// <summary>Switches the Fluent theme of WPF and Volt's own colour dictionary together.</summary>
public static class ThemeService
{
    public static bool IsDark { get; private set; }
    public static event Action? Changed;

    public static void Apply(ThemeChoice choice)
    {
        bool dark = choice switch
        {
            ThemeChoice.Dark => true,
            ThemeChoice.Light => false,
            _ => SystemUsesDarkTheme(),
        };
        IsDark = dark;
        var app = Application.Current;
        app.ThemeMode = dark ? ThemeMode.Dark : ThemeMode.Light;

        var dictionaries = app.Resources.MergedDictionaries;
        var old = dictionaries.FirstOrDefault(d => d.Source?.OriginalString.Contains("/Themes/Colors.", StringComparison.Ordinal) == true);
        var fresh = new ResourceDictionary { Source = new Uri($"/Volt;component/Themes/Colors.{(dark ? "Dark" : "Light")}.xaml", UriKind.Relative) };
        if (old is null) dictionaries.Add(fresh);
        else dictionaries[dictionaries.IndexOf(old)] = fresh;
        // Selection fill follows the Windows accent colour (a tint of it), like Windows 11 apps.
        try
        {
            var accent = SystemColors.AccentColor;
            fresh["SelectedNavBrush"] = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(dark ? (byte)0x38 : (byte)0x26, accent.R, accent.G, accent.B));
        }
        catch (Exception) { /* keep the palette colour */ }
        Changed?.Invoke();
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
