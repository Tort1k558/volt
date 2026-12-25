using System.IO;
using System.Text.RegularExpressions;

namespace Volt.Desktop.Services;

/// <summary>
/// Cuts out of a text for others what names a person or a PC. Windows is never asked for such names, but devices, printers and
/// programs carry them: "Ivan's headphones", "HP on \\\\IVAN-PC", "C:\\Users\\ivan\\...".
/// </summary>
internal static partial class PrivateData
{
    /// <summary>Names of accounts and PCs that are ordinary words of a report. Cutting them out would only spoil it.</summary>
    private static readonly HashSet<string> Harmless = new(StringComparer.OrdinalIgnoreCase)
    {
        "user", "admin", "administrator", "home", "game", "gamer", "gaming", "windows", "desktop", "laptop", "intel", "nvidia", "asus", "acer", "dell", "lenovo", "msi", "gigabyte", "samsung", "microsoft",
        "пользователь", "админ", "администратор", "компьютер", "дом",
    };
    private const string Cut = "•••";

    public static string Clean(string text) => Clean(text, Environment.UserName, Environment.MachineName, Path.GetFileName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));

    internal static string Clean(string text, params string[] names)
    {
        if (text.Length == 0) return text;
        text = Profile().Replace(text, m => m.Groups[1].Value + Cut);
        text = Share().Replace(text, @"\\" + Cut);
        foreach (string name in names.Where(n => n.Length >= 3 && !Harmless.Contains(n)).Distinct(StringComparer.OrdinalIgnoreCase))
            // Only as a word of its own: "Max" must not turn "Maximum" into something unreadable.
            text = Regex.Replace(text, $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(name)}(?![\p{{L}}\p{{N}}])", Cut, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return text;
    }

    [GeneratedRegex(@"([A-Za-z]:\\Users\\)[^\\/:*?""<>|]+", RegexOptions.IgnoreCase)] private static partial Regex Profile();
    [GeneratedRegex(@"(?<![\\\w])\\\\[^\\\s.?][^\\\s]*")] private static partial Regex Share();
}
