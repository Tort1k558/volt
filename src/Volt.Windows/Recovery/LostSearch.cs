using System.Globalization;

namespace Volt.Windows.Recovery;

/// <summary>
/// The words somebody looks for: parts of names and folders, or a day or month. Cameras call their pictures IMG_2041 and put
/// thousands into one folder; the day is all that people remember of them.
/// </summary>
public sealed class LostSearch
{
    private static readonly string[] Days = ["d.M.yyyy", "yyyy-M-d"], Months = ["M.yyyy", "yyyy-M"];
    private readonly (string Text, DateTime From, DateTime To)[] _words;

    /// <param name="culture">For days as people write them here, like 7/18/2026.</param>
    public LostSearch(string text, CultureInfo culture) => _words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w =>
    {
        var plain = CultureInfo.InvariantCulture;
        if (DateTime.TryParseExact(w, Days, plain, DateTimeStyles.None, out var day) || DateTime.TryParseExact(w, culture.DateTimeFormat.ShortDatePattern, culture, DateTimeStyles.None, out day)) return (w, day, day.AddDays(1));
        return DateTime.TryParseExact(w, Months, plain, DateTimeStyles.None, out var month) && month.Year is > 1900 and < 9999 ? (w, month, month.AddMonths(1)) : (w, default, default);
    }).ToArray();

    /// <remarks>A name may contain a date as well; whatever fits is shown.</remarks>
    public bool Fits(LostFile f)
    {
        foreach (var (text, from, to) in _words)
            if (!f.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase) && !f.Folder.Contains(text, StringComparison.CurrentCultureIgnoreCase)
                && !(to > from && f.ModifiedUtc?.ToLocalTime() is { } changed && changed >= from && changed < to)) return false;
        return true;
    }
}
