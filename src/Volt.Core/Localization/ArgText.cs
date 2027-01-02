using System.Globalization;
using System.Text.RegularExpressions;

namespace Volt.Core.Localization;

/// <summary>
/// Numbers, dates and sizes inside the arguments of a finding. A finding is made once and may be shown in another language later, so it
/// holds the value itself, and only the page puts it into words: "2,8" and "30.12.2026" in Russian, "2.8" and "12/30/2026" in English.
/// </summary>
public static partial class ArgText
{
    private const char Begin = '\u0001', End = '\u0002';
    private static string Of(string kind, string value) => $"{Begin}{kind}|{value}{End}";

    /// <param name="digits">Most digits behind the point; one is always shown.</param>
    public static string Number(double value, int digits = 1) => Of("n" + digits.ToString(CultureInfo.InvariantCulture), value.ToString("R", CultureInfo.InvariantCulture));
    /// <summary>A text by its key, for what has no name of its own.</summary>
    public static string Word(string key) => Of("w", key);
    public static string Size(long bytes) => Of("size", bytes.ToString(CultureInfo.InvariantCulture));
    public static string Day(DateTime utc) => At("d", utc);
    /// <summary>Day and time.</summary>
    public static string Moment(DateTime utc) => At("g", utc);
    /// <summary>The time of the day alone.</summary>
    public static string Clock(DateTime utc) => At("t", utc);
    private static string At(string kind, DateTime utc) => Of(kind, utc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));

    [GeneratedRegex("\u0001([a-z]+)([0-9]?)\\|([^\u0002]*)\u0002")]
    private static partial Regex Marked();

    public static string Show(string text, CultureInfo culture) => !text.Contains(Begin) ? text : Marked().Replace(text, m => m.Groups[1].Value switch
    {
        "n" => double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture).ToString("0.0" + new string('#', Math.Max(0, m.Groups[2].Value[0] - '1')), culture),
        "size" => ValueFormatter.Bytes(long.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture), culture),
        "w" => Localizer.Load(culture.TwoLetterISOLanguageName == "ru" ? "ru" : "en").GetValueOrDefault(m.Groups[3].Value, m.Groups[3].Value),
        var format => DateTime.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToLocalTime().ToString(format, culture),
    });

    public static string[] Show(IEnumerable<string> all, CultureInfo culture) => [.. all.Select(a => Show(a, culture))];

    /// <summary>"2026-12-30" or "2026-12-30 14:05", as the lists of Windows are stored, in the usual form of the language; anything else stays.</summary>
    public static string Date(string stored, CultureInfo culture) =>
        DateTime.TryParseExact(stored, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day.ToString("d", culture)
        : DateTime.TryParseExact(stored, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var moment) ? moment.ToString("g", culture) : stored;
}
