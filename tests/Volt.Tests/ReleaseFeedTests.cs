using Volt.Desktop.Services;
using Volt.Desktop.ViewModels;

namespace Volt.Tests;

/// <summary>GitHub refuses to answer after 60 questions an hour from one address, which many people may share.</summary>
public class ReleaseFeedTests
{
    private static string Entry(string tag, string notes) => $"<entry><id>tag:github.com,2008:Repository/1/{tag}</id><updated>2026-12-28T09:52:11Z</updated><link rel=\"alternate\" type=\"text/html\" href=\"https://github.com/Tort1k558/volt/releases/tag/{tag}\"/><title>Volt</title><content type=\"html\">{System.Net.WebUtility.HtmlEncode(notes)}</content></entry>";
    private static string Feed(params string[] entries) => "<?xml version=\"1.0\" encoding=\"UTF-8\"?><feed xmlns=\"http://www.w3.org/2005/Atom\"><link href=\"https://github.com/Tort1k558/volt/releases\"/>" + string.Concat(entries) + "</feed>";

    [Fact]
    public void New_versions_are_found_in_the_feed_as_well()
    {
        const string notes = "<h2>[1.0.0-beta.12]</h2>\n<h3>Fixed</h3>\n<ul>\n<li>The <strong>start</strong> &amp; more</li>\n</ul>\n<h3>По-русски</h3>\n<ul>\n<li><strong>Запуск</strong> &quot;быстрее&quot;</li>\n</ul>";
        var all = OnlineService.FromFeed(Feed(Entry("v1.0.0-beta.12", notes), Entry("v1.0.0-beta.9", ""), Entry("v0.201.0-alpha.1", ""), Entry("../../evil", "")));
        Assert.Equal(["v1.0.0-beta.12", "v1.0.0-beta.9", "v0.201.0-alpha.1"], all.Select(r => r.Tag));
        Assert.Equal([false, false, true], all.Select(r => r.Prerelease));
        var newest = Assert.Single(OnlineService.Newer(all, "1.0.0-beta.11"));
        Assert.Equal(["https://github.com/Tort1k558/volt/releases/download/v1.0.0-beta.12/Volt-1.0.0-beta.12-win-x64.zip", "https://github.com/Tort1k558/volt/releases/download/v1.0.0-beta.12/Volt-1.0.0-beta.12-win-x64.zip.sha256"], newest.Assets!.Select(a => a.Url));
        Assert.Equal("•  Запуск \"быстрее\"", UpdateViewModel.ShortNotes(newest.Notes!, "ru"));
        Assert.Equal("•  The start & more", UpdateViewModel.ShortNotes(newest.Notes!, "en"));
        Assert.Empty(OnlineService.FromFeed(Feed()));
    }
}
