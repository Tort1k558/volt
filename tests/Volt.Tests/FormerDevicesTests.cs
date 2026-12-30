using Volt.Core.Analysis;
using Volt.Core.Model;
using Volt.Desktop.Services;
using Volt.Desktop.ViewModels;

namespace Volt.Tests;

/// <summary>Headphones and phones are called after their owner. Names of paired ones are cut out; former ones stood in the history of drivers.</summary>
public class FormerDevicesTests
{
    [Fact]
    public void Names_of_devices_that_are_gone_do_not_leave_the_PC()
    {
        ConfigSnapshot before = new() { Drivers = ["Headphones of Anna|X|1", "Realtek Audio|Realtek|1"] }, now = new() { Drivers = ["Realtek Audio|Realtek|2"] };
        Assert.Equal(["Headphones of Anna"], ConfigHistory.Compare(before, now).Where(c => SystemViewModel.IsGone(c, now)).Select(c => c.Item));
        Assert.False(SystemViewModel.IsGone(new("bios", "BIOS", "1", "2"), now));

        var history = new InfoSection("History", "", "history");
        history.Rows.Add(new InfoRow("Driver: Headphones of Anna", "removed: 1") { Private = true });
        history.Rows.Add(new InfoRow("Driver: Realtek Audio", "1 to 2"));
        string html = PcReport.Html(new ReportContent { Details = { history } }, s => s);
        Assert.DoesNotContain("Anna", html);
        Assert.Contains("Realtek Audio", html);
    }
}
