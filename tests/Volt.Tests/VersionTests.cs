using Volt.Desktop.Services;

namespace Volt.Tests;

public class VersionTests
{
    [Theory]
    [InlineData("v0.2.0-alpha.1", "0.1.0-alpha.1", 1)]
    [InlineData("v0.1.0", "0.1.0-alpha.1", 1)]
    [InlineData("v0.1.0-alpha.2", "0.1.0-alpha.10", -1)]
    [InlineData("v0.1.0-alpha.1", "0.1.0-alpha.1+abc", 0)]
    [InlineData("v0.1.0-beta.1", "0.1.0-alpha.3", 1)]
    public void Release_versions_are_ordered(string a, string b, int sign) =>
        Assert.Equal(sign, Math.Sign(OnlineService.CompareVersions(a, b)));
}
