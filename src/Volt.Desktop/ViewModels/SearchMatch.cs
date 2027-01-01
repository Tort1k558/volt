using System.Text;

namespace Volt.Desktop.ViewModels;

/// <summary>
/// Finds what is meant and not only what is written: people type "the stick will not eject" and not the title of a page. Knows forms of
/// words by their beginning, forgives a slip of the finger, and passes over words that say nothing.
/// </summary>
internal static class SearchMatch
{
    /// <summary>Titles with words of their own, "find." + key in the texts: how people call the same thing.</summary>
    internal static readonly string[] Known =
    [
        "trouble.game", "trouble.net", "trouble.crash", "trouble.sound", "trouble.slow", "trouble.space", "trouble.heat", "trouble.boot", "trouble.files",
        "search.mic", "search.print", "search.hold", "search.readonly", "search.usb", "search.sleep", "search.disk", "nav.recovery", "nav.memory", "nav.stress", "nav.diskspeed", "nav.dpc", "nav.cleaner", "nav.health",
        "nav.overlay", "nav.disks", "nav.sensors", "nav.drivers", "nav.optimization", "nav.system", "nav.overclock", "nav.benchmark", "report.pc.button",
        "nav.settings", "nav.sessions", "nav.compare", "nav.crashes", "nav.space", "record.start",
    ];

    private static readonly HashSet<string> Empty = new((
        "the a an my is are to of in on it its and why how does do not cannot can t be i with for by from has have this that when me " +
        "after before while all any just being been but or as at if so there what which will would even find get take takes taken using use one s m ve don " +
        "не на в во и с со у к от за из по до мой моя мое мне меня что как почему это сам сама само все очень я или а при для только если когда после себе все всё мне нас свой свою каждый каждые").Split(' '));

    /// <summary>Said in every question and telling little: "laptop battery drains" is about the battery.</summary>
    private static readonly HashSet<string> Weak = new((
        "windows pc computer laptop desktop old new brand really very problem issue trouble help 7 8 10 11 " +
        "компьютер комп пк ноутбук ноут винда виндовс windows проблема помогите работает").Split(' '));

    private const string Latin = "qwertyuiop[]asdfghjkl;'zxcvbnm,.`", Cyrillic = "йцукенгшщзхъфывапролджэячсмитьбюё";
    /// <summary>"ytn pderf" is "нет звука" typed without changing the keyboard, and the other way round.</summary>
    internal static string OtherLayout(string text) => string.Concat(text.ToLowerInvariant().Select(c => Latin.IndexOf(c) is >= 0 and var i ? Cyrillic[i] : Cyrillic.IndexOf(c) is >= 0 and var k ? Latin[k] : c));

    internal static List<string> Words(string text)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        foreach (char c in text + " ")
            if (char.IsLetterOrDigit(c)) word.Append(char.ToLowerInvariant(c) is 'ё' ? 'е' : char.ToLowerInvariant(c));
            else if (word.Length > 0) { words.Add(word.ToString()); word.Clear(); }
        return words;
    }

    /// <summary>0 = something else, 4 = the same word.</summary>
    internal static double Alike(string asked, string word)
    {
        if (asked == word) return 4;
        if (word.StartsWith(asked, StringComparison.Ordinal)) return asked.Length >= 3 ? 3 : 2;
        int same = 0;
        while (same < asked.Length && same < word.Length && asked[same] == word[same]) same++;
        if (same >= 4 && same >= Math.Min(asked.Length, word.Length) * 0.6) return 2.5; // another form of the word
        if (asked.Length >= 3 && word.Contains(asked, StringComparison.Ordinal)) return 2;
        if (asked.Length >= 5 && word.Length >= 4 && Slips(asked, word) <= (asked.Length >= 9 ? 2 : 1)) return 1.5;
        return 0;
    }

    /// <summary>Letters that are wrong, missing, too many or swapped.</summary>
    private static int Slips(string a, string b)
    {
        if (Math.Abs(a.Length - b.Length) > 2) return 9;
        var d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (int j = 0; j <= b.Length; j++) d[0, j] = j;
        for (int i = 1; i <= a.Length; i++)
            for (int j = 1; j <= b.Length; j++)
            {
                d[i, j] = Math.Min(Math.Min(d[i - 1, j], d[i, j - 1]) + 1, d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
            }
        return d[a.Length, b.Length];
    }

    internal static IEnumerable<SearchItem> Find(IEnumerable<SearchItem> items, string query)
    {
        var list = items as IReadOnlyCollection<SearchItem> ?? [.. items];
        var found = Look(list, query).ToList();
        // Only when nothing fits as it was typed: the names of sensors and programs are Latin in both languages.
        return found.Count > 0 ? found : Look(list, OtherLayout(query));
    }

    private static IEnumerable<SearchItem> Look(IEnumerable<SearchItem> items, string query)
    {
        var all = Words(query);
        var asked = all.Where(w => !Empty.Contains(w)).ToList();
        if (asked.Count == 0) asked = all;
        if (asked.Count == 0) return [];
        var whole = new List<(SearchItem Item, double Score)>();
        var partly = new List<(SearchItem Item, double Score)>();
        var hardly = new List<(SearchItem Item, double Score)>();
        foreach (var item in items)
        {
            double score = 0;
            int hits = 0;
            foreach (string w in asked)
            {
                double best = Math.Max(Best(w, item.TitleWords), Math.Max(Best(w, item.OtherNames) * 0.95, Best(w, item.AboutWords) * 0.4));
                if (best > 0) hits++;
                score += Weak.Contains(w) ? best * 0.4 : best;
            }
            if (hits == 0) continue;
            if (item.TitleWords.Length > 0 && Alike(asked[0], item.TitleWords[0]) >= 3) score += 0.5;
            if (item.OtherNames.Length > 0) score += 0.3;
            if (hits == asked.Count) whole.Add((item, score));
            // Half of a long question is enough for what has names of its own; among hundreds of sensors it would be noise.
            else if (item.OtherNames.Length > 0 && hits * 2 >= asked.Count && score >= 2.5) partly.Add((item, score));
            else if (item.OtherNames.Length > 0 && score >= 2.5) hardly.Add((item, score));
        }
        static IEnumerable<SearchItem> Sorted(List<(SearchItem Item, double Score)> found) => found.OrderByDescending(f => f.Score).ThenBy(f => f.Item.Title.Length).Select(f => f.Item);
        // One known word in a long question is better than an empty list.
        return whole.Count + partly.Count > 0 ? Sorted(whole).Concat(Sorted(partly).Take(6)) : Sorted(hardly).Take(4);

        static double Best(string w, string[] words)
        {
            double best = 0;
            foreach (string x in words) best = Math.Max(best, Alike(w, x));
            return best;
        }
    }
}
