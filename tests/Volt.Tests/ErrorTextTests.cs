using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using Volt.Desktop.Infrastructure;

namespace Volt.Tests;

public class ErrorTextTests
{
    /// <summary>"No such host is known (api.github.com:443)" and "Exception from HRESULT: 0x8024402C" help nobody.</summary>
    [Fact]
    public void Errors_of_the_network_are_told_in_plain_words()
    {
        string none = Loc.T("error.noAnswer");
        Assert.Equal(none, ErrorText.Of(new HttpRequestException("No such host is known. (api.github.com:443)")));
        Assert.Equal(none, ErrorText.Of(new TaskCanceledException()));
        foreach (uint code in new[] { 0x8024402Cu, 0x80072EE7u, 0x80072EFDu, 0x80072F8Fu }) Assert.Equal(none, ErrorText.Of(new COMException("", unchecked((int)code))));
        Assert.Contains("403", ErrorText.Of(new HttpRequestException("", null, HttpStatusCode.Forbidden)));
        Assert.Equal(Loc.T("error.wmi"), ErrorText.Of(new COMException("", unchecked((int)0x80070422))));
        // Everything else keeps its own words: 0x80240016 is an installation that is under way already.
        Assert.Equal("other", ErrorText.Of(new COMException("other", unchecked((int)0x80240016))));
        Assert.Equal("full", ErrorText.Of(new System.IO.IOException("full")));
    }
}
