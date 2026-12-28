using Volt.Windows.Crashes;

namespace Volt.Tests;

/// <summary>"Windows 11 PC restarted automatically?" (superuser.com/questions/1821706).</summary>
public class PlannedRestartTests
{
    private static readonly DateTime Day = new(2026, 12, 20, 3, 0, 0, DateTimeKind.Utc);
    private static PlannedRestart? Of(params (int Hour, int Id, string Program, string Reason)[] notes) => PlannedRestarts.Last(notes.Select(n => (Day.AddHours(n.Hour), n.Id, n.Program, n.Reason)));

    [Fact]
    public void The_program_that_asked_is_named_and_the_user_is_not()
    {
        Assert.Equal(new PlannedRestart(Day, "faceitclient.exe", false), Of((0, 1074, @"C:\Program Files\FACEIT\faceitclient.exe (T)", "0x80040002")));
        Assert.Equal(new PlannedRestart(Day, "MoUsoCoreWorker.exe", true), Of((0, 1074, @"C:\Windows\uus\AMD64\MoUsoCoreWorker.exe (PC)", "0x80020010")));
        Assert.Equal(new PlannedRestart(Day, "svchost.exe", true), Of((0, 1074, @"C:\Windows\system32\svchost.exe (PC)", "0x80020010")));
        Assert.Null(Of((0, 1074, @"C:\Windows\Explorer.EXE (T)", "0x0"), (1, 1074, @"C:\Windows\system32\winlogon.exe (T)", "0x500ff")));
        Assert.Null(Of((0, 1074, @"C:\Windows\system32\svchost.exe (PC)", "0x0"))); // nobody knows which service
        Assert.Null(Of());
    }

    [Fact]
    public void The_last_one_counts_and_one_that_was_stopped_does_not()
    {
        Assert.Equal("b.exe", Of((5, 1074, @"C:\b.exe", "0x0"), (1, 1074, @"C:\a (x86)\a.exe (PC)", "0x0"))?.By);
        Assert.Null(Of((1, 1074, @"C:\a.exe (PC)", "0x0"), (2, 1075, "", "")));
    }
}
