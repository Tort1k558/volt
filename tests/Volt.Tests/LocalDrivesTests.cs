using System.Diagnostics;
using Volt.Desktop.Services;

namespace Volt.Tests;

public class LocalDrivesTests
{
    /// <summary>One drive that is dying must not keep the others, let alone the window.</summary>
    [Fact]
    public async Task A_drive_that_does_not_answer_is_left_out()
    {
        using var never = new ManualResetEventSlim();
        var clock = Stopwatch.StartNew();
        var asking = LocalDrives.AskAsync(new[] { "A", "B", "C", "D" }, d => { if (d == "B") never.Wait(120_000); if (d == "C") throw new System.IO.IOException(); return d; }, TimeSpan.FromSeconds(6));
        Assert.False(asking.IsCompleted); // whoever asks has not been held up until the answer
        Assert.Equal(["A", "D"], await asking);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(60)); // and nobody has waited for the silent one
        never.Set();
    }

    [Fact]
    public async Task The_other_drives_join_the_one_of_Windows()
    {
        var list = new System.Collections.ObjectModel.ObservableCollection<string> { LocalDrives.System };
        await LocalDrives.FillAsync(list, removable: false, d => d);
        Assert.Equal(list.Distinct().OrderBy(d => d), list);
        Assert.Contains(LocalDrives.System, list);
    }
}
