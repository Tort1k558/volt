using System.Text.RegularExpressions;
using Volt.Core.Localization;

namespace Volt.Tests;

/// <summary>A text sent people to "Windows settings → Advanced", and there has never been such a tab.</summary>
public class QuotedPlacesTests
{
    [Theory]
    [InlineData("en", @"Windows settings")]
    [InlineData("ru", @"Настройк[аеиу] Windows")]
    public void Places_named_in_the_texts_exist(string language, string page)
    {
        var texts = Localizer.Load(language);
        // What stands on that page: its tabs, the parts of the tab "More", and the buttons in them.
        string[][] steps =
        [
            [texts["opt.tab.settings"], texts["opt.tab.startup"], texts["opt.tab.more"]],
            [texts["opt.tab.pagefile"], texts["opt.tab.maintenance"]],
            texts.Where(t => t.Key.StartsWith("opt.m.", StringComparison.Ordinal) && t.Key.EndsWith(".title", StringComparison.Ordinal)).Select(t => t.Value).ToArray(),
        ];
        int seen = 0;
        var wrong = new List<string>();
        foreach (var (key, text) in texts)
            foreach (Match m in Regex.Matches(Regex.Replace(text, "[\"«»]", ""), page + @"((?: → [^→\n]+)+)"))
            {
                seen++;
                var way = m.Groups[1].Value.Split(" → ", StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < way.Length; i++)
                    if (i >= steps.Length || !steps[i].Any(s => way[i].StartsWith(s, StringComparison.Ordinal))) { wrong.Add($"{key}: {way[i]}"); break; }
            }
        Assert.Empty(wrong);
        Assert.True(seen >= 5, $"only {seen} found: the page has got another name");
    }
}
