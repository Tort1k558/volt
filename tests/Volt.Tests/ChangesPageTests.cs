using System.Text.RegularExpressions;

namespace Volt.Tests;

/// <summary>The page "What Volt changes on your PC" is a promise: both languages have to say the same, and what it points to has to exist.</summary>
public class ChangesPageTests
{
    private static string Docs()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Volt.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "docs");
    }

    [Fact]
    public void Both_languages_list_the_same_and_every_link_leads_somewhere()
    {
        string[] en = File.ReadAllLines(Path.Combine(Docs(), "CHANGES-ON-YOUR-PC.md")), ru = File.ReadAllLines(Path.Combine(Docs(), "CHANGES-ON-YOUR-PC.ru.md"));
        static int[] Rows(string[] page) => [.. string.Join('\n', page).Split("\n## ").Select(part => part.Split('\n').Count(l => l.StartsWith("| **", StringComparison.Ordinal)))];
        Assert.Equal(Rows(en), Rows(ru));
        Assert.True(Rows(en).Sum() > 15);
        Assert.All(en.Concat(ru).Where(l => l.StartsWith("| **", StringComparison.Ordinal)), l => Assert.Equal(4, l.Count(c => c == '|'))); // what, asks, back
        foreach (Match link in Regex.Matches(string.Join('\n', en.Concat(ru)), @"\]\(([^)#]+)\)"))
            Assert.True(File.Exists(Path.GetFullPath(Path.Combine(Docs(), link.Groups[1].Value))), link.Groups[1].Value);
    }
}
