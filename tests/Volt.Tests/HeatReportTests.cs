using Volt.Core.Analysis;
using Volt.Core.Model;
using Volt.Windows.Inventory;

namespace Volt.Tests;

public class HeatReportTests
{
    private static double[] R(double v, int n) => Enumerable.Repeat(v, n).ToArray();
    private static SessionData Data(params (MetricRole Role, double[] V)[] series)
    {
        long[] t = Enumerable.Range(0, series[0].V.Length).Select(i => i * 1000L).ToArray();
        return new()
        {
            Info = new(), Devices = [], FrameOffsetsMs = t, FrameUtcMs = t,
            Series = series.Select(s => new Series { Metric = new($"m{s.Role}", "d", "", MetricKind.Other, "", "T", s.Role), T = t, V = s.V, S = s.V.Select(x => double.IsNaN(x) ? SampleStatus.ReadError : SampleStatus.Ok).ToArray() }).ToList(),
        };
    }

    [Fact]
    public void A_game_that_has_ended_still_counts()
    {
        var h = HeatReport.Of(Data((MetricRole.CpuTemperature, [.. R(93, 300), .. R(45, 600)]), (MetricRole.GpuHotspot, R(70, 900)), (MetricRole.CpuLoadTotal, [.. R(80, 300), .. R(4, 600)])));
        Assert.Equal(("hot", 93d, 80d), (h.Verdict, h.Cpu, h.CpuLoad));
        Assert.Equal(15, h.Minutes, 1);
    }

    [Fact]
    public void A_peak_of_a_second_is_not_heat()
    {
        double[] cpu = R(60, 600);
        cpu[100] = 97;
        Assert.Equal("fine", HeatReport.Of(Data((MetricRole.CpuTemperature, cpu), (MetricRole.GpuTemperature, R(65, 600)), (MetricRole.GpuLoad, R(98, 600)))).Verdict);
    }

    [Theory]
    [InlineData(double.NaN, 60, 90, "partly")] // no administrator rights: nothing is known about the processor
    [InlineData(70, double.NaN, 90, "partly")]
    [InlineData(double.NaN, double.NaN, 90, "none")]
    [InlineData(70, 60, 10, "idle")]
    [InlineData(70, 60, double.NaN, "idle")]
    [InlineData(70, 60, 90, "fine")]
    [InlineData(double.NaN, 101, 10, "hot")]
    public void Fine_is_said_only_when_everything_was_measured_under_load(double cpu, double gpu, double load, string verdict) =>
        Assert.Equal(verdict, new HeatReport(cpu, gpu, load, double.NaN, 0).Verdict);

    /// <summary>75 degrees without work, because of dust in the fan (superuser.com/questions/1808266). "Not hot" was the answer.</summary>
    [Fact]
    public void Heat_without_work_is_not_called_cool()
    {
        static string Of(double[] cpu, double[] load, int threads = 8) => HeatReport.Of(Data((MetricRole.CpuTemperature, cpu), (MetricRole.GpuHotspot, R(50, cpu.Length)), (MetricRole.CpuLoadTotal, load), (MetricRole.GpuLoad, R(2, cpu.Length))), threads).Verdict;
        Assert.Equal("restHot", Of(R(77, 900), R(5, 900)));
        Assert.Equal("restHot", Of(R(77, 900), Enumerable.Range(0, 900).Select(i => i % 60 == 0 ? 40.0 : 4).ToArray())); // a moment of work now and then
        Assert.Equal("idle", Of(R(77, 900), R(20, 900), 32)); // six threads at full speed are work
        Assert.Equal("idle", Of(R(77, 900), R(5, 900), 32));  // even one and a half
        Assert.Equal("restHot", Of([.. R(96, 300), .. R(78, 600)], [.. R(90, 300), .. R(5, 600)])); // the cooler is the reason, not the game
        Assert.Equal("idle", Of(R(55, 900), R(5, 900)));
        Assert.Equal("warm", Of(R(83, 900), R(38, 900))); // a laptop that plays a film
        // A PC that cools down after a game is not hot at rest.
        Assert.Equal("fine", Of([.. R(85, 600), .. R(72, 170), .. R(48, 400)], [.. R(80, 600), .. R(5, 570)]));
        Assert.Equal("fine", Of([.. R(85, 600), .. R(75, 100)], [.. R(80, 600), .. R(5, 100)]));
    }

    [Theory]
    [InlineData("restHot")]
    [InlineData("warm")]
    public void Every_new_answer_has_its_words(string key)
    {
        Assert.NotEqual("trouble.heat." + key, Volt.Desktop.Infrastructure.Loc.T("trouble.heat." + key));
        Assert.NotEqual("trouble.heat." + key + ".text", Volt.Desktop.Infrastructure.Loc.T("trouble.heat." + key + ".text"));
    }

    [Fact]
    public void A_hard_disk_has_no_endurance()
    {
        Assert.Null(DiskDetails.WearOf("HDD", 0));
        Assert.Null(DiskDetails.WearOf("", 0));
        Assert.Equal(7, DiskDetails.WearOf("SSD", 7));
        Assert.Null(DiskDetails.WearOf("SSD", 0)); // "not known" as well, and not "as new"
        Assert.Null(DiskDetails.WearOf("SSD", null));
    }

    [Fact]
    public void A_drive_without_a_verdict_is_named_instead_of_left_out()
    {
        var items = new List<HealthItem>();
        HealthCheck.Storage(items, [new DiskDetail { Model = "Good", Health = "healthy", ReliabilityAvailable = true }, new DiskDetail { Model = "Mute", Health = "unknown" }], "C:", 200L << 30, 500L << 30);
        Assert.Equal((HealthLevel.NotChecked, "Mute"), items.Single(i => i.Key == "disk.unknown") is var u ? (u.Level, u.Args[0]) : default);
        Assert.DoesNotContain(items, i => i.Key == "disk.healthy");
    }

    [Fact]
    public void Without_error_counters_the_check_says_so()
    {
        var items = new List<HealthItem>();
        HealthCheck.Storage(items, [new DiskDetail { Model = "Good", Health = "healthy" }], "C:", 200L << 30, 500L << 30);
        Assert.Contains(items, i => i is { Key: "disk.noCounters", Level: HealthLevel.NotChecked });
        items.Clear();
        HealthCheck.Storage(items, [], "C:", 200L << 30, 500L << 30);
        Assert.Contains(items, i => i is { Key: "disk.none", Level: HealthLevel.NotChecked });
    }
}
