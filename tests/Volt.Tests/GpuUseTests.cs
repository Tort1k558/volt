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

    private const string Weak = "0x00000000_0x0000D3F1", Strong = "0x00000000_0x0000A2B7";
    private static readonly GraphicsCard Inside = new(Weak, "Radeon Graphics", 4L << 30), Discrete = new(Strong, "RTX 4060", 8L << 30);

    [Fact]
    public void The_work_of_the_game_is_counted_for_each_card()
    {
        var use = new GpuUse();
        for (int i = 0; i < 2; i++)
            use.Add([($"pid_10_luid_{Weak}_phys_0_eng_0_engtype_3D", 80 + i * 10), ($"pid_10_luid_{Weak}_phys_0_eng_3_engtype_Video Decode 1", 99),
                ($"pid_10_luid_{Strong}_phys_0_eng_1_engtype_Copy", 60), ($"pid_10_luid_{Strong}_phys_0_eng_0_engtype_High Priority 3D", 2), ($"pid_20_luid_{Strong}_phys_0_eng_0_engtype_3D", 50), ("pid_10_broken", 5)], [], game: 10, Name);
        Assert.Equal((85d, 2d, 2), (use.GameByCard[Weak], use.GameByCard[Strong], use.GameByCard.Count));
        use.Clear();
        Assert.Empty(use.GameByCard);
    }

    /// <summary>"Force my laptop to use the dedicated GPU" (superuser.com/questions/1815471).</summary>
    [Fact]
    public void A_game_on_the_card_inside_the_processor_is_told_only_when_that_is_certain()
    {
        static WrongCard? Of(double weak, double strong, bool? shares = true, params GraphicsCard[] cards) =>
            GameCard.Judge(new Dictionary<string, double> { [Weak] = weak, [Strong] = strong }, cards.Length > 0 ? cards : [Inside, Discrete], c => c == Inside ? shares : false);
        Assert.Equal(new WrongCard("Radeon Graphics", "RTX 4060"), Of(85, 2));
        Assert.Null(Of(3, 90));          // as it should be
        Assert.Null(Of(50, 40));         // both work
        Assert.Null(Of(5, 0));           // a menu, hardly any work
        Assert.Null(Of(85, 0, false));   // two real cards: the owner may have chosen
        Assert.Null(Of(85, 0, null));    // nobody knows
        Assert.Null(Of(85, 0, true, Inside));                                          // there is no other
        Assert.Null(Of(85, 0, true, Inside, Discrete with { DedicatedBytes = 1L << 30 })); // hardly better
        Assert.Null(GameCard.Judge(new Dictionary<string, double>(), [Inside, Discrete], _ => true));
    }

    [Fact]
    public void The_wrong_card_is_kept_with_the_recording_and_goes_with_it()
    {
        using var dir = new TempDir();
        using var db = VoltDatabase.Open(dir.Path);
        long id = db.CreateSession(new SessionInfo { Name = "x", StartedUtc = DateTime.UtcNow, PeriodMs = 1000 }, [], []);
        Assert.Null(db.LoadWrongCard(id));
        db.SaveWrongCard(id, new("a", "b"));
        db.SaveWrongCard(id, new("Radeon Graphics", "RTX 4060"));
        Assert.Equal(new WrongCard("Radeon Graphics", "RTX 4060"), db.LoadWrongCard(id));
        db.SaveWrongCard(id, null);
        Assert.Null(db.LoadWrongCard(id));
        db.SaveWrongCard(id, new("a", "b"));
        db.DeleteSession(id);
        Assert.Null(db.LoadWrongCard(id));
    }

    /// <summary>The card that computes on the processor has no memory of its own, and every Windows has it.</summary>
    [Fact]
    public void Direct3D_tells_which_card_has_no_memory_of_its_own()
    {
        using var factory = Vortice.DXGI.DXGI.CreateDXGIFactory1<Vortice.DXGI.IDXGIFactory1>();
        for (uint i = 0; factory.EnumAdapters1(i, out var adapter).Success; i++)
            using (adapter)
                if ((adapter.Description1.Flags & Vortice.DXGI.AdapterFlags.Software) != 0)
                {
                    var luid = adapter.Description1.Luid;
                    Assert.True(Volt.Gpu.GpuFeatures.SharesMemory(new($"0x{luid.HighPart:X8}_0x{luid.LowPart:X8}", "software", 0)));
                    return;
                }
        Assert.Fail("no software card");
    }

    [Fact]
    public void Nobody_answers_for_a_card_that_is_not_there() => Assert.Null(Volt.Gpu.GpuFeatures.SharesMemory(new("0x7FFFFFFF_0xFFFFFFFF", "", 0)));

    [Fact]
    public void The_answer_names_both_cards()
    {
        var nothing = new BottleneckResult(new Dictionary<Limiter, double>(), 0, Limiter.Other);
        Assert.False(new Volt.Desktop.ViewModels.StutterPanel(StutterReport.Empty, [], nothing, []).HasLimits);
        var panel = new Volt.Desktop.ViewModels.StutterPanel(StutterReport.Empty, [], nothing, [], null, new("Radeon Graphics", "RTX 4060"));
        Assert.True(panel.HasLimits);
        Assert.Contains("Radeon Graphics", panel.LimitAdvice);
        Assert.Contains("RTX 4060", panel.LimitAdvice);
    }

    [Fact]
    public void Cards_are_named_as_the_counters_name_them() =>
        Assert.All(Volt.Gpu.GpuFeatures.Cards(), c => Assert.Matches("^0x[0-9A-F]{8}_0x[0-9A-F]{8}$", c.Id));
}
