using Volt.Core.Analysis;
using Volt.Core.Model;
using Volt.Storage;

namespace Volt.Tests;

public class GpuUseTests
{
    private const string Luid = "luid_0x00000000_0x0000D3F1_phys_0";
    private static string? Name(int id) => id switch { 20 or 21 => "python", 30 => "chrome", _ => null };

    [Fact]
    public void Programs_are_added_up_and_the_game_is_left_out()
    {
        var use = new GpuUse();
        for (int i = 0; i < 2; i++)
            use.Add([($"pid_10_{Luid}_eng_0_engtype_3D", 70), ($"pid_20_{Luid}_eng_5_engtype_Compute_0", i == 0 ? 80 : 60), ($"pid_21_{Luid}_eng_5_engtype_Compute_0", 10),
                    ($"pid_20_{Luid}_eng_0_engtype_3D", 5), ($"pid_30_{Luid}_eng_0_engtype_3D", 0.4), ("garbage", 9), ("pid_x_", 9)],
                [($"pid_10_{Luid}", 5e9), ($"pid_20_{Luid}", 10.0 * (1 << 30)), ($"pid_30_{Luid}", 300 << 20), ($"pid_99_{Luid}", 1e9)], game: 10, Name);
        var top = use.Top();
        // The busiest engine counts, not the sum of engines that work side by side.
        Assert.Equal([new GpuUser("python", 80, 10240), new GpuUser("chrome", 0.4, 300)], top);
        Assert.Equal([true, false], top.Select(u => u.Matters));
        use.Clear();
        Assert.Empty(use.Top());
    }

    [Fact]
    public void They_are_kept_with_the_recording_and_go_with_it()
    {
        using var dir = new TempDir();
        using var db = VoltDatabase.Open(dir.Path);
        long id = db.CreateSession(new SessionInfo { Name = "x", StartedUtc = DateTime.UtcNow, PeriodMs = 1000 }, [], []);
        db.SaveGpuUsers(id, [new("old", 1, 1)]);
        db.SaveGpuUsers(id, [new("python", 97, 10240), new("dwm", 3, 600)]);
        Assert.Equal([new("python", 97, 10240), new("dwm", 3, 600)], db.LoadGpuUsers(id));
        db.DeleteSession(id);
        Assert.Empty(db.LoadGpuUsers(id));
    }

    [Fact]
    public void Only_a_large_program_that_can_be_closed_is_worth_a_word_at_the_start_of_a_game()
    {
        const double card = 12272;
        Assert.Equal("python", GpuUse.Hog([new("dwm", 1, 9000), new("python", 0, 8130), new("chrome", 5, 900)], card)?.Name);
        Assert.Null(GpuUse.Hog([new("chrome", 5, 2900)], card)); // less than a quarter
        Assert.Null(GpuUse.Hog([new("chrome", 5, 1500)], 4096)); // a small card: more than a quarter, but an ordinary browser
        Assert.Null(GpuUse.Hog([new("python", 90, 8000)], 0));
        Assert.Null(GpuUse.Hog([], card));
    }
}
