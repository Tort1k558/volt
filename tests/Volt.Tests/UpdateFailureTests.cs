using Volt.Desktop.ViewModels;
using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>"Update stuck on endless Retry" (superuser.com/questions/1001649, 948316, 1355912).</summary>
public class UpdateFailureTests
{
    private static readonly DateTime Now = new(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
    private const string November = "2026-11 Cumulative Update for Windows 11 Version 24H2 for x64-based Systems (KB5070001) (26100.7001)", December = "2026-12 Cumulative Update for Windows 11 Version 25H2 for x64-based Systems (KB5072002) (26200.7502)";
    private static UpdateAttempt Fail(double daysAgo, uint code = 0x80073712, string title = December) => new(Now.AddDays(-daysAgo), title, false, code);
    private static UpdateAttempt Done(double daysAgo, string title = December) => new(Now.AddDays(-daysAgo), title, true, 0);

    [Fact]
    public void An_update_that_fails_again_and_again_is_named_with_its_cause()
    {
        var f = UpdateFailures.Judge([Fail(5), Fail(3), Fail(1)], Now)!;
        Assert.Equal((December, 3, 0x80073712u, "store"), (f.Title, f.Times, f.Code, f.Kind));
    }

    [Fact]
    public void What_has_worked_out_since_is_no_trouble()
    {
        Assert.Null(UpdateFailures.Judge([Fail(5), Fail(3), Done(1)], Now));
        Assert.Null(UpdateFailures.Judge([Fail(9, title: November), Fail(8, title: November), Done(1)], Now)); // the next month brings everything along
        Assert.NotNull(UpdateFailures.Judge([Done(9), Fail(3), Fail(1)], Now));
        Assert.NotNull(UpdateFailures.Judge([Fail(3), Fail(1), Done(0.5, "Security Intelligence Update - KB2267602 (Version 1.2.3)")], Now)); // another one
    }

    [Fact]
    public void One_attempt_is_chance()
    {
        Assert.Null(UpdateFailures.Judge([Fail(1)], Now));
        Assert.Null(UpdateFailures.Judge([Fail(1), Fail(0.99)], Now)); // written down twice
        Assert.Null(UpdateFailures.Judge([Fail(25), Fail(20)], Now)); // Windows has given up long ago
        Assert.Null(UpdateFailures.Judge([], Now));
        Assert.Null(UpdateFailures.Judge([Fail(3, title: "9NBLGGH4NNS1-Microsoft.DesktopAppInstaller"), Fail(1, title: "9NBLGGH4NNS1-Microsoft.DesktopAppInstaller")], Now));
    }

    [Fact]
    public void The_event_of_Windows_is_read()
    {
        static string Xml(string code) => $"<Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><EventData><Data Name='errorCode'>{code}</Data><Data Name='updateTitle'>{December}</Data><Data Name='updateRevisionNumber'>200</Data></EventData></Event>";
        Assert.Equal(new UpdateAttempt(Now, December, false, 0x800F0922), UpdateFailures.Parse(20, Now, Xml("0x800f0922")));
        Assert.Equal(0x80070070, UpdateFailures.Parse(20, Now, Xml("-2147024784"))!.Code);
        Assert.Null(UpdateFailures.Parse(20, Now, Xml("")));
        Assert.True(UpdateFailures.Parse(19, Now, Xml(""))!.Installed);
        Assert.NotNull(UpdateFailures.Read()); // the log of this PC, whatever is in it
    }

    [Theory]
    [InlineData(0x80070070, "space")]
    [InlineData(0x800F081F, "store")]
    [InlineData(0x80072EE2, "network")]
    [InlineData(0x80070422, "service")]
    [InlineData(0xC1900101, "driver")]
    [InlineData(0x80070103, "newer")]
    [InlineData(0x80070020, "locked")]
    [InlineData(0x80070643, "other")]
    public void Every_cause_has_its_words(uint code, string kind)
    {
        Assert.Equal(kind, UpdateFailures.Kind(code));
        var items = new List<HealthItem>();
        HealthCheck.Updates(items, UpdateFailures.Judge([Fail(3, code), Fail(1, code)], Now));
        var row = new HealthRow(Assert.Single(items));
        Assert.Equal(kind == "newer" ? HealthLevel.Info : HealthLevel.Warning, row.Level);
        Assert.DoesNotContain("health.update", row.Title);
        Assert.Contains("KB5072002", row.Detail);
        Assert.Contains($"0x{code:X8}", row.Detail);
        Assert.True(row.HasAdvice);
    }

    [Fact]
    public void Without_a_failure_nothing_is_said()
    {
        var items = new List<HealthItem>();
        HealthCheck.Updates(items, null);
        Assert.Empty(items);
    }
}
