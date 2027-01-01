using Volt.Desktop.ViewModels;

namespace Volt.Tests;

/// <summary>Measuring the network takes 12 seconds; nobody has to wait for it.</summary>
public class TroubleTests
{
    private static async Task Until(Task t) => await t.WaitAsync(TimeSpan.FromSeconds(90));

    [Fact]
    public async Task A_late_answer_does_not_replace_a_newer_one()
    {
        var trouble = new TroubleViewModel(null!);
        var (slow, quick) = (new TaskCompletionSource<string>(), new TaskCompletionSource<string>());
        var shown = new List<string>();
        CancellationToken first = default;
        var a = trouble.AskAsync(t => { first = t; return slow.Task; }, shown.Add);
        var b = trouble.AskAsync(_ => quick.Task, shown.Add);
        Assert.True(first.IsCancellationRequested);
        quick.SetResult("second");
        await Until(b);
        slow.SetResult("first");
        await Until(a);
        Assert.Equal(["second"], shown);
    }

    [Fact]
    public async Task A_closed_answer_stays_closed()
    {
        var trouble = new TroubleViewModel(null!);
        var (good, bad) = (new TaskCompletionSource<string>(), new TaskCompletionSource<string>());
        var shown = new List<string>();
        var a = trouble.AskAsync(_ => good.Task, shown.Add);
        trouble.CloseCommand.Execute(null);
        good.SetResult("late");
        await Until(a);
        var b = trouble.AskAsync(_ => bad.Task, shown.Add, "trouble.net.failed");
        trouble.CloseCommand.Execute(null);
        bad.SetException(new InvalidOperationException("late as well"));
        await Until(b);
        Assert.Empty(shown);
        Assert.False(trouble.HasAnswer);
    }

    [Fact]
    public async Task A_failure_is_told_as_long_as_somebody_waits_for_it()
    {
        var trouble = new TroubleViewModel(null!);
        await Until(trouble.AskAsync<string>(_ => throw new InvalidOperationException("no network"), _ => { }, "trouble.net.failed"));
        Assert.True(trouble.HasAnswer);
        Assert.Contains("no network", trouble.Text);
        Assert.NotEmpty(trouble.Answer.Step);
    }
}
