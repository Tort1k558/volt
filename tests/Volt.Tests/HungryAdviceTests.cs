using Volt.Desktop.Infrastructure;
using Volt.Desktop.ViewModels;
using Xunit;

namespace Volt.Tests;

public class HungryAdviceTests
{
    [Theory]
    [InlineData("MsMpEng.exe")]
    [InlineData("System")]
    [InlineData("dwm.exe")]
    [InlineData("")]
    public void Nobody_is_told_to_close_a_part_of_windows(string hungry) => Assert.Equal(Loc.T("stut.advice.Paging"), FreezeReport.PagingAdvice(hungry));

    [Fact]
    public void A_program_is_named_and_linux_is_shut_down_its_own_way()
    {
        Assert.Contains("chrome", FreezeReport.PagingAdvice("chrome.exe"), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(Loc.T("frz.advice.part.wsl"), FreezeReport.PagingAdvice("vmmem"));
    }
}
