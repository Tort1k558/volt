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
