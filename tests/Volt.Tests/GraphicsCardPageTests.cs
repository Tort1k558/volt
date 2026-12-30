using Volt.Core.Model;
using Volt.Core.Sampling;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.Services;
using Volt.Desktop.ViewModels;
using Volt.Gpu;

namespace Volt.Tests;

/// <summary>The page "Graphics card" for those whose card Volt cannot tune, and for those whose settings have disappeared.</summary>
public class GraphicsCardPageTests
{
    /// <summary>"Ryzen 9 7950X + RX 7900 XTX: This GPU doesn't support manual graphics tuning" (GPUOpen-LibrariesAndSDKs/ADLX, issue 10).</summary>
    [Fact]
    public void The_card_that_can_be_tuned_is_chosen_and_not_the_first_one()
    {
        Assert.Equal(1, AmdTuning.Choose([(false, false), (true, true)]));
        Assert.Equal(0, AmdTuning.Choose([(true, true), (false, false)]));
        Assert.Equal(1, AmdTuning.Choose([(true, false), (true, true)]));
        Assert.Equal(1, AmdTuning.Choose([(false, false), (false, true)])); // none can be tuned: the real card is spoken about
        Assert.Equal(0, AmdTuning.Choose([(true, true), (true, true)]));
        Assert.Equal(-1, AmdTuning.Choose([]));
    }

    private static readonly DateTime Applied = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
    private static AmdTuningState State(bool factory, int power = 0, int clock = 2600, int voltage = 1200, int vram = 1000) =>
        new("RX 6700 XT", factory, new(-6, 15, 1), power, new(500, 2800, 5), clock, null, null, new(800, 1200, 1), voltage, new(1000, 1075, 1), vram, false, false, false);
    private static readonly GpuTuned Mine = GpuTuned.Of(State(false, 10, 2700, 1100, 1050), "31.0.1", Applied);

    [Fact]
    public void Settings_that_are_gone_are_noticed_with_the_likely_reason()
    {
        Assert.Equal("unknown", TuningLoss.Judge(Mine, State(true), "31.0.1", null));
        Assert.Equal("unknown", TuningLoss.Judge(Mine, State(true), "31.0.1", Applied.AddDays(-3))); // it crashed before that
        Assert.Equal("update", TuningLoss.Judge(Mine, State(true), "32.0.9", null));
        Assert.Equal("crash", TuningLoss.Judge(Mine, State(true), "32.0.9", Applied.AddDays(2))); // the careful answer comes first
        Assert.Null(TuningLoss.Judge(null, State(true), "", null));
        Assert.Null(TuningLoss.Judge(Mine, State(false, 5), "31.0.1", null)); // changed by hand in Adrenalin
        Assert.Null(TuningLoss.Judge(Mine, State(true, 10, 2700, 1100, 1050), "31.0.1", null)); // still there, whatever the driver calls it
        Assert.Null(TuningLoss.Judge(Mine, State(true) with { GpuName = "Another card" }, "31.0.1", null));
    }

    /// <summary>Applied in January, a power cut in February without any loss, a new driver in March: "the driver or the PC went down" was the wrong answer.</summary>
    [Fact]
    public void Only_what_happened_after_they_were_last_seen_can_have_taken_them()
    {
        var seen = TuningLoss.After(Mine, State(false, 10, 2700, 1100, 1050), "31.0.1", Applied.AddDays(40))!;
        Assert.Equal("update", TuningLoss.Judge(seen, State(true), "32.0.9", Applied.AddDays(30)));
        Assert.Equal("crash", TuningLoss.Judge(seen, State(true), "32.0.9", Applied.AddDays(41)));
        // They have outlived a driver as well.
        seen = TuningLoss.After(seen, State(false, 10, 2700, 1100, 1050), "32.0.9", Applied.AddDays(50))!;
        Assert.Equal("unknown", TuningLoss.Judge(seen, State(true), "32.0.9", null));
        Assert.Equal((1100, Applied), (seen.Voltage, seen.AppliedUtc));
    }

    [Fact]
    public void Settings_changed_on_purpose_are_not_missed()
    {
        Assert.Null(TuningLoss.After(Mine, State(false, 15, 2700, 1150, 1050), "31.0.1", Applied.AddDays(2))); // in Adrenalin, and back to factory later
        Assert.Same(Mine, TuningLoss.After(Mine, State(true), "31.0.1", Applied)); // lost ones are kept until the user has answered
        Assert.Same(Mine, TuningLoss.After(Mine, State(false, 15) with { GpuName = "Another card" }, "31.0.1", Applied));
    }

    /// <summary>A card of a laptop that sleeps tells nothing, and nothing is not "gone".</summary>
    [Fact]
    public void A_card_that_tells_no_values_has_lost_none()
    {
        AmdTuningState silent = new("RX 6700 XT", true, null, null, null, null, null, null, null, null, null, null, false, false, false);
        Assert.Null(TuningLoss.Judge(Mine, silent, "31.0.1", null));
        Assert.Equal("unknown", TuningLoss.Judge(Mine, silent with { Voltage = 1200 }, "31.0.1", null));
    }

    [Fact]
    public void After_a_crash_the_same_values_are_not_proposed_again()
    {
        Assert.Equal((10, 2700, 1100, 1050), TuningLoss.Again(Mine, State(true), "update"));
        Assert.Equal((10, 2600, 1125, 1000), TuningLoss.Again(Mine, State(true), "crash")); // more voltage, no raised clocks
        var tiny = GpuTuned.Of(State(false, voltage: 1190), "", Applied);
        Assert.Equal(1200, TuningLoss.Again(tiny, State(true), "crash").Voltage); // never above the factory
        // The new driver allows less, or the control is gone.
        Assert.Equal((5, 2700, null, 1050), TuningLoss.Again(Mine, State(true) with { PowerRange = new(-6, 5, 1), VoltageRange = null }, "update"));
        foreach (string reason in new[] { "crash", "update", "unknown" })
            foreach (string part in new[] { "title", "detail" }) Assert.True(Loc.Instance.Localizer.Has($"health.gpu.lost.{reason}.{part}"));
        Assert.Equal("nav.overclock", new HealthRow(new("graphics", "gpu.lost.crash", Volt.Windows.Inventory.HealthLevel.Warning, "x")).Destination);
    }

    [Fact]
    public void What_was_set_survives_a_restart()
    {
        using var dir = new TempDir();
        string path = Path.Combine(dir.Path, "settings.json");
        new AppSettings { GpuTuned = Mine }.Save(path);
        Assert.Equal((1100, "31.0.1", Applied), AppSettings.Load(path).GpuTuned is { } g ? (g.Voltage, g.Driver, g.AppliedUtc) : default);
    }

    private static readonly DeviceInfo Card = new("gpu", DeviceKind.Gpu, "NVIDIA GeForce RTX 3070");
    private static GpuFacts Facts(double heatMax, double powerMax, double loadMax, double? limit = 93, (double?, double?) driver = default, SampleStatus status = SampleStatus.Ok)
    {
        List<MetricInfo> metrics = [M(MetricRole.GpuTemperature, "other"), M(MetricRole.GpuTemperature), M(MetricRole.GpuPower), M(MetricRole.GpuLoad)];
        static MetricInfo M(MetricRole role, string device = "gpu") => new(device + role, device, "x", MetricKind.Other, "", "T", role);
        LiveValue V(double max) => new(status == SampleStatus.Ok ? 40 : double.NaN, status, true, 30, 40, max, 60, DateTime.UtcNow);
        return GpuFacts.Of(Card, metrics, [V(200), V(heatMax), V(powerMax), V(loadMax)], limit, driver);
    }

    [Fact]
    public void What_stops_a_card_is_said_only_when_it_is_known()
    {
        (double?, double?) watts = (220, 220);
        Assert.Equal("idle", Facts(50, 60, 20, driver: watts).Verdict);
        Assert.Equal("power", Facts(75, 218, 99, driver: watts).Verdict);
        Assert.Equal("heat", Facts(92, 218, 99, driver: watts).Verdict);
        Assert.Equal("room", Facts(75, 150, 99, driver: watts).Verdict);
        Assert.Equal("partly", Facts(75, 150, 99, limit: null).Verdict); // AMD and Intel tell no limits
        Assert.Equal("partly", Facts(75, 150, 99).Verdict); // many laptops do not tell that of the power
        Assert.Equal("asleep", Facts(75, 150, 99, status: SampleStatus.Stale).Verdict);
        Assert.Equal("silent", GpuFacts.Of(Card, [], [], null, default).Verdict);
        Assert.True(Facts(75, 150, 99, driver: (176, 220)).PowerLowered);
        Assert.False(Facts(75, 150, 99, driver: watts).PowerLowered);
        foreach (string v in new[] { "asleep", "silent", "heat", "power", "idle", "room", "partly" }) Assert.True(Loc.Instance.Localizer.Has($"gpu.state.{v}.text"));
        var shown = new GpuCardStatus(Facts(75, 150, 99, driver: (176, 220)));
        Assert.Contains("176", shown.Text);
        Assert.Contains("93", shown.HeatMore);
    }

    [Theory]
    [InlineData("NVIDIA GeForce RTX 3070", 1, "cap.nvidia", "nvidia.limit", "nvidia.start")]
    [InlineData("NVIDIA GeForce RTX 4060 Laptop GPU", 2, "cap.nvidia", "which", "nvidia.limit", "nvidia.start")]
    [InlineData("Intel(R) Arc(TM) A770 Graphics", 1, "cap.intel", "intel.limit")]
    [InlineData("Intel(R) UHD Graphics 770", 1, "cap.intel", "memory")]
    [InlineData("Intel(R) Iris(R) Xe Graphics", 1, "cap.intel", "memory")]
    [InlineData("Intel(R) Arc(TM) Graphics", 1, "cap.intel", "memory")]
    [InlineData("AMD Radeon(TM) Graphics", 1, "cap.amd", "memory")]
    [InlineData("AMD Radeon 780M Graphics", 1, "cap.amd", "memory")]
    [InlineData("AMD Radeon RX 7900 XTX", 1, "cap.amd", "amd.limit")]
    [InlineData("Microsoft Hyper-V Video", 1)]
    public void Every_card_gets_advice_of_its_own(string card, int cards, params string[] steps)
    {
        Assert.Equal(steps, GpuHelp.Steps(card, cards));
        foreach (string s in steps) Assert.True(Loc.Instance.Localizer.Has("gpu.help." + s), s);
        Assert.Equal(steps.Length > 0, GpuHelp.Tool(card) is not null);
    }
}
