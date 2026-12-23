using Volt.Desktop.Services;

namespace Volt.Tests;

public class RunLogTests
{
    private static readonly DateTime Alive = new(2026, 12, 23, 14, 32, 0, DateTimeKind.Utc);

    [Fact]
    public void A_proper_end_leaves_no_question()
    {
        using var dir = new TempDir();
        using (var first = new RunLog(dir.Path)) { first.Begin("1.0", elevated: true); Assert.Null(first.Unfinished); first.End("closed"); }
        using var second = new RunLog(dir.Path);
        second.Begin("1.0", elevated: false);
        Assert.Null(second.Unfinished);
        string text = File.ReadAllText(Path.Combine(dir.Path, RunLog.FileName));
        Assert.Contains("started 1.0, administrator", text);
        Assert.Contains("ended: closed", text);
    }

    [Fact]
    public void An_end_without_goodbye_is_noticed_with_the_last_sign_of_life()
    {
        using var dir = new TempDir();
        using (var first = new RunLog(dir.Path)) first.Begin("1.0", true); // killed: nobody calls End
        File.SetLastWriteTimeUtc(Path.Combine(dir.Path, RunLog.MarkerName), Alive);
        using var second = new RunLog(dir.Path);
        second.Begin("1.0", true);
        Assert.Equal(Alive, second.Unfinished);
    }

    [Fact]
    public void The_logs_of_windows_tell_who_ended_it()
    {
        DateTime before = Alive.AddHours(-5), boot = Alive.AddMinutes(3);
        Assert.Equal("killed", RunLog.Judge(Alive, [before], [before], null).Kind); // the PC simply went on
        Assert.Equal("pc", RunLog.Judge(Alive, [before, boot], [boot.AddSeconds(5)], null).Kind);
        Assert.Equal("pc", RunLog.Judge(Alive, [before, Alive.AddHours(9)], [Alive.AddHours(9).AddSeconds(5)], null).Kind); // switched on again much later
        Assert.Equal("shutdown", RunLog.Judge(Alive, [before, boot], [before], null).Kind);
        Assert.Equal(new RunEnd("crashed", "ntdll.dll c0000005"), RunLog.Judge(Alive, [before], [], "ntdll.dll c0000005"));
        Assert.Equal("unknown", RunLog.Judge(Alive, [], [], null).Kind);
    }

    [Fact]
    public void Every_kind_has_its_texts()
    {
        foreach (string kind in new[] { "pc", "shutdown", "crashed", "killed", "unknown" })
            Assert.True(Volt.Desktop.Infrastructure.Loc.Instance.Localizer.Has("run.end." + kind), kind);
    }
}
