using Microsoft.Win32;

namespace Volt.Desktop.Services;

/// <summary>"Text size" of the accessibility settings of Windows. WPF does not know it, so Volt enlarges its whole window by it.</summary>
internal static class TextSize
{
    /// <summary>1 to 2.25, as Windows allows.</summary>
    public static double Read()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Accessibility");
            return key?.GetValue("TextScaleFactor") is int percent ? Math.Clamp(percent / 100.0, 1, 2.25) : 1;
        }
        catch (Exception) { return 1; }
    }

    /// <summary>As much of the wish as the window has room for: the pages are made for 600 x 480 points and more.</summary>
    public static double Fit(double wish, double width, double height) => Math.Max(1, Math.Min(wish, Math.Min(width / 600, height / 480)));
}
