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
        var patience = TimeSpan.FromSeconds(8);
        var clock = Stopwatch.StartNew();
        var asking = LocalDrives.AskAsync(new[] { "A", "B", "C", "D" }, d => { if (d == "B") never.Wait(120_000); if (d == "C") throw new System.IO.IOException(); return d; }, patience);
        // Whoever asks is not held up while the drives think. Not finished alone would not tell: it could have waited first and then begun.
        Assert.True(clock.Elapsed < patience * 0.75, $"held up for {clock.Elapsed.TotalSeconds:0.0} s");
        Assert.False(asking.IsCompleted);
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
