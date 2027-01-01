using System.Text.RegularExpressions;
using Volt.Desktop.Services;

namespace Volt.Tests;

public class ProblemReportTests
{
    /// <summary>GitHub ignores a name it does not know: the form would open empty, and nobody would notice.</summary>
    [Fact]
    public void Every_value_has_a_field_in_the_form()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Volt.slnx"))) dir = dir.Parent;
        string form = File.ReadAllText(Path.Combine(dir!.FullName, ".github", "ISSUE_TEMPLATE", ProblemReport.Template));
        var fields = Regex.Matches(form, @"^\s+id: (\w+)\s*$", RegexOptions.Multiline).Select(m => m.Groups[1].Value).ToList();

        var query = new Uri(ProblemReport.Url("1.0.0", "Windows 11", false, false)).Query.TrimStart('?').Split('&').Select(p => p.Split('=')[0]).ToList();

        Assert.Equal(["template", "version", "pc"], query);
        Assert.All(query.Skip(1), name => Assert.Contains(name, fields));
    }

    [Fact]
    public void Says_the_version_windows_and_rights()
    {
        string url = Uri.UnescapeDataString(ProblemReport.Url("1.0.0-beta.35+abc123", "Windows 11 Pro 24H2 (26100.4061)", true, false));

        Assert.Contains("&version=1.0.0-beta.35&", url); // without the commit
        Assert.EndsWith("&pc=Windows 11 Pro 24H2 (26100.4061)\nAdministrator: yes, PawnIO: no\n", url);
    }
}
