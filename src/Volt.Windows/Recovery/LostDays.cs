using System.Globalization;

namespace Volt.Windows.Recovery;

/// <summary>
/// The finds like a photo album, by the day they were made. Nothing is read for it: the file table knows when a file was last written, for
/// a photo the moment it was taken, and for finds by content the camera has written it into the picture.
/// </summary>
public static class LostDays
{
    /// <summary>More days than this are shown by month first.</summary>
    public const int MostDays = 31;

    /// <param name="path">"" = everything, "2026-07" = a month, "2026-07-18" = a day, <see cref="LostFolders.Unknown"/> = without a date.</param>
    /// <returns>Months or days, the latest first, or the files of a day in the order of their time.</returns>
    public static (List<LostFolder> Groups, List<LostFile> Files) Open(IEnumerable<LostFile> files, string path)
    {
        if (path == LostFolders.Unknown) return ([], files.Where(f => DayOf(f) is null).OrderByDescending(f => f.Size).ToList());
        var days = new Dictionary<DateTime, List<LostFile>>();
        var unknown = new List<LostFile>();
        foreach (var f in files)
        {
            if (DayOf(f) is not { } day) { unknown.Add(f); continue; }
            if (!days.TryGetValue(day, out var list)) days[day] = list = [];
            list.Add(f);
        }
        if (Parse(path) is { } at && path.Length == 10) return ([], Timed(days.GetValueOrDefault(at, [])));
        var wanted = days.Where(d => path.Length == 0 || Key(d.Key)[..7] == path).OrderByDescending(d => d.Key).ToList();
        // A single month is no place to stop at.
        bool months = path.Length == 0 && wanted.Count > MostDays && wanted.Select(d => Key(d.Key)[..7]).Distinct().Count() > 1;
        var groups = months ? wanted.GroupBy(d => Key(d.Key)[..7]).Select(g => new LostFolder(g.Key, g.Key, Timed(g.SelectMany(d => d.Value)))).ToList()
            : wanted.Select(d => new LostFolder(Key(d.Key), Key(d.Key), Timed(d.Value))).ToList();
        if (path.Length == 0 && unknown.Count > 0) groups.Add(new("", LostFolders.Unknown, unknown));
        return (groups, []);
    }

    /// <summary>The day here, or null: an empty field is read as 1601, and a camera whose clock was wrong has pictures from the future.</summary>
    public static DateTime? DayOf(LostFile f) => f.ModifiedUtc is { } at && at.Year >= 1900 && at < DateTime.UtcNow.AddDays(2) ? at.ToLocalTime().Date : null;

    private static List<LostFile> Timed(IEnumerable<LostFile> files) => files.OrderBy(f => f.ModifiedUtc).ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();
    private static string Key(DateTime day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static DateTime? Parse(string path) => DateTime.TryParseExact(path, ["yyyy-MM-dd", "yyyy-MM"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

    /// <summary>"Jul 18, 2026" or "July 2026", as people write it there; the names of the days of the week would not fit a narrow window.</summary>
    public static string Title(string path, CultureInfo culture) => Parse(path) is not { } day ? path : day.ToString(path.Length == 7 ? "MMMM yyyy" : culture.TwoLetterISOLanguageName == "ru" ? "d MMM yyyy" : "MMM d, yyyy", culture);
}
