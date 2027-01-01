using Volt.Core.Analysis;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.ViewModels;
using Volt.Storage;

namespace Volt.Tests;

/// <summary>Who has been found must be named in the advice, instead of sending the user to look.</summary>
public class StutterPanelTests
{
    private static readonly BottleneckResult NoLimits = new(new Dictionary<Limiter, double>(), 0, Limiter.Other);
    private static StutterReport Background(params string[] programs) => new(programs.Select((p, i) => new StutterFinding(i * 10_000, 170, StutterCause.Background, 60, 5, p)).ToList(),
        [new(StutterCause.Background, programs.Length, 0.05)], double.NaN, false, true, true);
    private static VoltDatabase.FreezeRow Caught(int at, string key, string culprit) => new(at, DateTime.UtcNow, at * 10_000, new(key, "game.exe", culprit, "", [], 170, 150, true, []));

    [Fact]
    public void The_program_met_most_often_is_named()
    {
        Assert.Contains("backup", new StutterPanel(Background("backup.exe", "backup.exe", "backup.exe", "other.exe"), [], NoLimits, []).Advice);
        // Nobody leads: the general advice stays.
        Assert.Equal(Loc.T("stut.advice.Background"), new StutterPanel(Background("a.exe", "b.exe", "c.exe", "d.exe"), [], NoLimits, []).Advice);
    }

    /// <summary>"Close this program" about the antivirus or a part of Windows helps nobody.</summary>
    [Theory]
    [InlineData("MsMpEng.exe", "defender")]
    [InlineData("System", "system")]
    [InlineData("dwm.exe", "dwm")]
    [InlineData("SearchIndexer.exe", "search")]
    [InlineData("TiWorker.exe", "update")]
    [InlineData("vmmemWSL", "wsl")]
    public void Parts_of_windows_get_advice_that_can_be_followed(string program, string part)
    {
        string expected = Loc.T("frz.advice.part." + part);
        Assert.Equal(expected, new StutterPanel(Background(program, program, program, program), [], NoLimits, []).Advice);
        foreach (string key in new[] { "other", "queue", "diskBusy", "diskOther" })
            Assert.Equal(expected, new StutterPanel(Background("a.exe", "a.exe"), [], NoLimits, [Caught(0, key, program), Caught(1, key, program)]).Advice);
    }

    /// <summary>Measured: nine stutters, seven of them alike, and the title said that they have different reasons.</summary>
    [Fact]
    public void Seven_of_nine_are_not_different_reasons()
    {
        StutterReport Of(params (StutterCause Cause, int Count)[] causes) => new([.. causes.SelectMany(c => Enumerable.Range(0, c.Count).Select(i => new StutterFinding(i * 10_000, 170, c.Cause, 60, 5, "")))], [.. causes.Select(c => new StutterCauseShare(c.Cause, c.Count, double.NaN))], double.NaN, false, true, true);
        Assert.Contains(Loc.T("stut.cause.Wait"), new StutterPanel(Of((StutterCause.Wait, 7), (StutterCause.Background, 1), (StutterCause.Game, 1)), [], NoLimits, []).Title);
        Assert.Contains(Loc.T("stut.cause.Loading"), new StutterPanel(Of((StutterCause.Wait, 5), (StutterCause.Loading, 4)), [], NoLimits, []).Title); // a cause one can act on
        Assert.Equal(Loc.F("stut.mixed", 9), new StutterPanel(Of((StutterCause.Wait, 3), (StutterCause.Background, 3), (StutterCause.Game, 3)), [], NoLimits, []).Title);
    }

    [Fact]
    public void The_game_is_accused_alone_only_when_drivers_were_looked_at()
    {
        StutterReport game = new([.. Enumerable.Range(0, 4).Select(i => new StutterFinding(i * 10_000, 170, StutterCause.Game, 170, double.NaN, ""))], [new(StutterCause.Game, 4, double.NaN)], double.NaN, false, true, true);
        string With(bool drivers, int examined) => new StutterPanel(game, [], NoLimits, [.. Enumerable.Range(0, examined).Select(i => { var c = Caught(i, "self", "game.exe"); return c with { Finding = c.Finding with { Drivers = drivers } }; })]).Advice;
        Assert.Equal(Loc.T("stut.advice.Game"), With(true, 4));
        foreach (string unsure in new[] { With(false, 4), With(true, 0), With(true, 1) }) Assert.EndsWith(Loc.T("stut.advice.Game.driver"), unsure);
    }

    [Fact]
    public void Who_keeps_the_drive_busy_or_takes_the_memory_is_in_the_advice()
    {
        var drive = new StutterPanel(Background("a.exe", "a.exe", "a.exe", "a.exe"), [], NoLimits, [Caught(0, "diskBusy", "cloudsync.exe"), Caught(1, "diskBusy", "cloudsync.exe")]);
        Assert.Contains("cloudsync", drive.Title);
        Assert.Contains("cloudsync", drive.Advice);
        var memory = new StutterPanel(Background("a.exe", "a.exe", "a.exe", "a.exe"), [], NoLimits, [.. Enumerable.Range(0, 4).Select(i => Caught(i, "paging", "browser.exe"))]);
        Assert.Contains(Loc.T("stut.cause.Paging"), memory.Title); // the browser is not called the culprit
        Assert.Contains("browser", memory.Advice);
        Assert.Equal(Loc.T("stut.advice.Paging"), new StutterPanel(Background("a.exe", "a.exe", "a.exe", "a.exe"), [], NoLimits, [.. Enumerable.Range(0, 4).Select(i => Caught(i, "paging", ""))]).Advice);
    }

    [Fact]
    public void What_the_exact_examination_found_comes_first()
    {
        // As in the first recording of the bench: two of five by the same program, the others by the game itself.
        var freezes = new[] { Caught(0, "other", "scanner.exe"), Caught(1, "self", "game.exe"), Caught(2, "other", "scanner.exe"), Caught(3, "self", "game.exe"), Caught(4, "self", "game.exe") };
        string advice = new StutterPanel(Background("clang.exe", "clang.exe", "clang.exe", "clang.exe", "clang.exe"), [], NoLimits, freezes).Advice;
        Assert.DoesNotContain("clang", advice);
    }
}