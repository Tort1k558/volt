using System.Text.Json;
using System.Text.RegularExpressions;

namespace Volt.Tests;

public class LocalizationUsageTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Volt.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Volt.slnx not found above the test output.");
    }

    /// <summary>"Home → All checks" in a guide is of no use when the button is called "Health check".</summary>
    [Theory]
    [InlineData("en")]
    [InlineData("ru")]
    public void Guides_call_pages_and_buttons_by_their_names(string language)
    {
        char[] around = [' ', '*', '«', '»', '"', '“', '”', '…', '›', '.', ',', ';', ':', '(', ')', '?'];
        string Plain(string text) => text.Trim(around).ToLowerInvariant();
        var texts = Volt.Core.Localization.Localizer.Load(language);
        var known = texts.Values.Where(v => v.Length is > 3 and < 90).Select(Plain).Where(v => v.Length > 3).ToHashSet();
        var pages = texts.Where(t => t.Key.StartsWith("nav.", StringComparison.Ordinal)).Select(t => Plain(t.Value)).ToList();
        string root = RepoRoot();
        bool Russian(string file) => file.EndsWith(".ru.md", StringComparison.Ordinal) || file.Contains($"{Path.DirectorySeparatorChar}ru{Path.DirectorySeparatorChar}");
        var files = new[] { "GUIDE.md", "GUIDE.ru.md", "FEATURES.md", "FEATURES.ru.md" }.Select(f => Path.Combine(root, "docs", f)).Concat([Path.Combine(root, "README.md"), Path.Combine(root, "README.ru.md")])
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "website"), "*.html", SearchOption.AllDirectories)).Where(f => Russian(f) == (language == "ru"));
        var wrong = new List<string>();
        int seen = 0;
        foreach (string file in files)
            foreach (string line in File.ReadLines(file).Where(l => l.Contains('→')))
            {
                var parts = System.Text.RegularExpressions.Regex.Replace(line, "<[^>]+>", "").Split('→');
                for (int i = 0; i + 1 < parts.Length; i++)
                {
                    if (!pages.Any(Plain(parts[i]).EndsWith)) continue;
                    string next = parts[i + 1].TrimStart(around);
                    // "choose the drive" is something to do and no name.
                    if (next.Length == 0 || !char.IsUpper(next[0])) continue;
                    string name = Plain(next.Split([',', ';', ':', '(', ')', '.', '!', '?', '*', '»', '"', '”'])[0]);
                    seen++;
                    if (!known.Contains(name) && !known.Any(k => name.StartsWith(k, StringComparison.Ordinal))) wrong.Add($"{Path.GetFileName(file)}: {name}");
                }
            }
        Assert.Empty(wrong);
        Assert.True(seen > 8, $"{seen}");
    }

    [Fact]
    public void Every_literal_key_in_code_and_xaml_exists_in_both_languages()
    {
        string root = RepoRoot();
        var keys = new Dictionary<string, HashSet<string>>();
        foreach (string lang in new[] { "en", "ru" })
        {
            var set = new HashSet<string>();
            foreach (string file in new[] { "ui", "core" })
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "src", "Volt.Core", "Localization", $"{file}.{lang}.json")));
                foreach (var p in doc.RootElement.EnumerateObject()) set.Add(p.Name);
            }
            keys[lang] = set;
        }
        var cs = new Regex(@"Loc\.(?:T|F)\(\s*""([a-zA-Z0-9_.\-]+[a-zA-Z0-9_\-])""");
        var xaml = new Regex(@"\{i:T ([a-zA-Z0-9_.\-]+)\}");
        var missing = new List<string>();
        foreach (string path in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.*", SearchOption.AllDirectories))
        {
            var regex = path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase) ? xaml : path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ? cs : null;
            if (regex is null || path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")) continue;
            foreach (Match m in regex.Matches(File.ReadAllText(path)))
                foreach (string lang in keys.Keys)
                    if (!keys[lang].Contains(m.Groups[1].Value)) missing.Add($"{lang}: {m.Groups[1].Value} ({Path.GetFileName(path)})");
        }
        Assert.Empty(missing);
    }
}
