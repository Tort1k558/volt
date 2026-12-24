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

    [Fact]
    public void What_the_exact_examination_found_comes_first()
    {
        // As in the first recording of the bench: two of five by the same program, the others by the game itself.
        var freezes = new[] { Caught(0, "other", "scanner.exe"), Caught(1, "self", "game.exe"), Caught(2, "other", "scanner.exe"), Caught(3, "self", "game.exe"), Caught(4, "self", "game.exe") };
        string advice = new StutterPanel(Background("clang.exe", "clang.exe", "clang.exe", "clang.exe", "clang.exe"), [], NoLimits, freezes).Advice;
        Assert.DoesNotContain("clang", advice);
    }
}