using Volt.Desktop.Infrastructure;
using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>"PC wakes up right after going to sleep" (superuser.com/questions/1788475, 1741169, 1716488, 1805312).</summary>
public class WakeUpTests
{
    private static readonly DateTime Day = new(2026, 12, 20, 22, 0, 0, DateTimeKind.Utc);
    private static WakeUp Of(double minutes, string device = "", string timer = "", int day = 0) => new(Day.AddDays(day), Day.AddDays(day).AddMinutes(minutes), device, timer);
    private static string Event(params (string Name, string Value)[] data) => "<Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><System><EventID>1</EventID></System><EventData>" +
        string.Concat(data.Select(d => $"<Data Name='{d.Name}'>{System.Security.SecurityElement.Escape(d.Value)}</Data>")) + "</EventData></Event>";

    [Fact]
    public void Every_form_of_the_note_is_read()
    {
        (string, string)[] times = [("SleepTime", "2026-12-21T20:49:37.5997289Z"), ("WakeTime", "2026-12-22T07:23:49.6402537Z")];
        // From a real PC: switched on by its owner, Windows names nobody.
        var none = WakeUps.Parse(Event([.. times, ("WakeSourceType", "0"), ("WakeSourceText", ""), ("WakeTimerOwner", ""), ("WakeTimerContext", "")]))!;
        Assert.Equal(("", "", 10), (none.Device, none.Timer, (int)(none.WokeUtc - none.SleptUtc).TotalHours));
        Assert.Equal("Intel(R) Ethernet Connection (7) I219-V", WakeUps.Parse(Event([.. times, ("WakeSourceType", "5"), ("WakeSourceText", "Intel(R) Ethernet Connection (7) I219-V")]))!.Device); // an older form without timers
        string Timer(string owner, string context) => WakeUps.Parse(Event([.. times, ("WakeSourceText", ""), ("WakeTimerOwner", owner), ("WakeTimerContext", context)]))!.Timer;
        const string program = @"\Device\HarddiskVolume3\Windows\System32\svchost.exe";
        Assert.Equal(@"Microsoft\Windows\UpdateOrchestrator\Reboot", Timer(program, @"Windows will execute 'NT TASK\Microsoft\Windows\UpdateOrchestrator\Reboot' scheduled task that requested waking the computer."));
        // The sentence of ubpm.dll.mui in a Russian Windows 11.
        Assert.Equal(@"Backup of Friday", Timer(program, @"Будет выполнено назначенное задание ""NT TASK\Backup of Friday"", запросившее вывод компьютера из спящего режима."));
        Assert.Equal("Alarm.exe", Timer(@"\Device\HarddiskVolume3\Alarm\Alarm.exe", ""));
        Assert.Null(WakeUps.Parse(Event(("SleepTime", "yesterday"))));
    }

    [Fact]
    public void Only_what_wakes_the_PC_often_and_unasked_is_told()
    {
        static Waker? Judge(params WakeUp[] w) => WakeUps.Judge(w);
        Assert.Equal(new Waker("timer", "Reboot", 3, Day.AddDays(2).AddMinutes(300)), Judge(Of(300, timer: "Reboot"), Of(300, timer: "Reboot", day: 1), Of(300, timer: "Reboot", day: 2)));
        Assert.Null(Judge(Of(300, timer: "Reboot"), Of(300, timer: "Reboot", day: 1)));                                       // twice may be chance
        Assert.Null(Judge([.. Enumerable.Range(0, 9).Select(i => Of(500, "USB Root Hub (USB 3.0)", day: i))]));                  // the owner in the morning
        Assert.Equal("device", Judge([.. Enumerable.Range(0, 3).Select(i => Of(0.2, "USB Root Hub (USB 3.0)", day: i))])?.Kind); // a hand that leaves the mouse
        Assert.Equal("network", Judge([.. Enumerable.Range(0, 3).Select(i => Of(90, "Realtek PCIe GbE Family Controller", day: i))])?.Kind);
        Assert.Null(Judge([.. Enumerable.Range(0, 9).Select(i => Of(1, day: i))]));                                            // nobody is named
        Assert.Null(Judge());
    }

    [Theory]
    [InlineData("timer")]
    [InlineData("network")]
    [InlineData("device")]
    public void Every_answer_has_its_words(string kind)
    {
        var items = new List<HealthItem>();
        HealthCheck.Woken(items, new(kind, "Something", 4, Day));
        var item = Assert.Single(items);
        foreach (string part in new[] { ".title", ".detail", ".advice" }) Assert.NotEqual($"health.{item.Key}{part}", Loc.F($"health.{item.Key}{part}", item.Args));
        Assert.Contains("4", Loc.F($"health.{item.Key}.title", item.Args));
        Assert.Contains("Something", Loc.F($"health.{item.Key}.detail", item.Args));
        HealthCheck.Woken(items, null);
        Assert.Single(items);
    }

    [Fact]
    public void The_real_log_can_be_read() => Assert.NotNull(WakeUps.Read());
}
