namespace Volt.Tests;

/// <summary>
/// There is one language for the whole program. A test that switches it changes the texts under every test that runs at the same time and
/// compares two of them, so these run when nobody else does.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public class LanguageCollection
{
    public const string Name = "language";
}

public class LanguageSwitchTests
{
    [Fact]
    public void Whoever_switches_the_language_runs_alone()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Volt.slnx"))) dir = dir.Parent;
        string call = "Set" + "Language(", mark = "[Collection(LanguageCollection." + "Name)]";
        var wrong = Directory.EnumerateFiles(Path.Combine(dir!.FullName, "tests", "Volt.Tests"), "*.cs").Where(f => File.ReadAllText(f) is var t && t.Contains(call, StringComparison.Ordinal) && !t.Contains(mark, StringComparison.Ordinal)).Select(Path.GetFileName).ToList();
        Assert.True(wrong.Count == 0, string.Join(", ", wrong));
    }
}
