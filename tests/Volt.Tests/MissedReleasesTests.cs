using Volt.Desktop.Services;
using Volt.Desktop.ViewModels;

namespace Volt.Tests;

public class MissedReleasesTests
{
    private static OnlineService.ReleaseInfo R(string tag, bool pre = true) => new(tag, "", pre, DateTime.UtcNow);
    private static string Note(int i) => $"## [0.{i}.0]\n\n### Added\n- **Lead {i}.** Details\n- Second {i}\n\n### Tested\n- Bench {i}\n\n### По-русски\n- **Главное {i}**\n- Второе {i}\n";

    [Fact]
    public void Versions_are_ordered_by_number_and_not_by_date_or_letters()
    {
        var all = new[] { R("v0.99.0-alpha.1"), R("v0.105.0-alpha.1"), R("v0.76.0-alpha.1"), R("v0.100.0-alpha.1") };
        Assert.Equal(["v0.105.0-alpha.1", "v0.100.0-alpha.1", "v0.99.0-alpha.1"], OnlineService.Newer(all, "0.76.0-alpha.1").Select(r => r.Tag));
        Assert.Empty(OnlineService.Newer(all, "0.105.0-alpha.1"));
        Assert.Equal(["v1.1.0"], OnlineService.Newer([R("v1.2.0-beta.1"), R("v1.1.0", pre: false)], "1.0.0").Select(r => r.Tag)); // a stable version is not led to test versions
    }

    [Fact]
    public void Who_missed_many_versions_sees_the_lead_of_each_and_how_many_more()
    {
        string text = UpdateViewModel.Summary(Enumerable.Range(0, 9).Select(i => Note(20 - i)).ToList(), "ru");
        var lines = text.Split('\n');
        Assert.Equal(7, lines.Length);
        Assert.Equal("•  Главное 20", lines[0]);
        Assert.DoesNotContain("Второе", text);
        Assert.Contains("3", lines[6]);
    }

    [Fact]
    public void One_version_shows_its_points_without_how_they_were_tested()
    {
        string text = UpdateViewModel.Summary([Note(5)], "en");
        Assert.Equal("•  Lead 5. Details\n•  Second 5", text);
        Assert.Equal("", UpdateViewModel.Summary([], "en"));
    }
}
