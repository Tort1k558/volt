using Volt.Core.Analysis;
using Volt.Core.Model;
using Volt.Desktop.Services;
using Volt.Desktop.ViewModels;
using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>"What is a normal temperature for an i7-2600K?" (superuser.com/questions/239230): the answer depends on the processor.</summary>
public class OwnLimitTests
{
    private static readonly Lazy<ReferenceCatalog> Catalog = new(() =>
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Volt.slnx"))) dir = dir.Parent;
        return new ReferenceCatalog(Path.Combine(dir!.FullName, "src", "Volt.Desktop", "Catalog"));
    });

    [Theory]
    [InlineData("AMD Ryzen 7 5800X 8-Core Processor", null, 90)]
    [InlineData("AMD Ryzen 7 7800X3D 8-Core Processor", null, 89)]
    [InlineData("AMD Ryzen 9 7950X 16-Core Processor", null, 95)]
    [InlineData("AMD Ryzen 7 5800H with Radeon Graphics", null, 105)]
    [InlineData("AMD Ryzen 7 7840HS w/ Radeon 780M Graphics", null, 100)] // Windows writes "w/" for newer laptops
    [InlineData("AMD Ryzen AI 9 HX 370 w/ Radeon 890M", null, 100)]
    [InlineData("AMD Ryzen 5 1600 Six-Core Processor", null, 95)] // and the number as a word for the first two generations
    [InlineData("AMD Ryzen 7 2700X Eight-Core Processor", null, 85)]
    [InlineData("11th Gen Intel(R) Core(TM) i7-1165G7 @ 2.80GHz", 100, 100)] // listed twice, with the same limit
    [InlineData("12th Gen Intel(R) Core(TM) i5-1235U", 100, 100)]
    [InlineData("AMD Ryzen Threadripper 2990WX 32-Core Processor", null, 68)]
    [InlineData("13th Gen Intel(R) Core(TM) i7-13700K", 100, 100)]
    [InlineData("Intel(R) Core(TM) i7-6700K CPU @ 4.00GHz", 100, 100)] // its maker lists none, the processor tells it
    [InlineData("Intel(R) Core(TM) i7-2600K CPU @ 3.40GHz", 98, 98)]
    [InlineData("Intel(R) Core(TM) i7-2600K CPU @ 3.40GHz", null, null)] // without the driver nobody tells
    [InlineData("Some new processor", 100, null)] // the library assumes 100 for what it does not know
    [InlineData("Some new processor", 0, null)]
    [InlineData("AMD FX(tm)-8350 Eight-Core Processor", null, null)] // its number means something else than its sensor
    public void The_limit_is_that_of_the_processor(string name, int? fromChip, int? limit) => Assert.Equal((double?)limit, HeatLimits.Processor(name, Catalog.Value, fromChip));

    [Theory]
    [InlineData(94, 100, "fine")]   // called "really too hot" before
    [InlineData(94, 95, "limit")]
    [InlineData(89, 90, "limit")]   // called "normal" before
    [InlineData(68, 68, "limit")]   // as well
    [InlineData(85, 95, "fine")]
    [InlineData(94, double.NaN, "hot")] // nothing is known: the general border stays
    [InlineData(85, double.NaN, "fine")]
    public void Heat_is_judged_by_the_limit(double cpu, double limit, string verdict) =>
        Assert.Equal(verdict, new HeatReport(cpu, 70, 95, 95, 10) { CpuLimit = limit }.Verdict);

    [Fact]
    public void A_card_without_a_hot_spot_is_judged_by_its_own_limit()
    {
        var card = new HeatReport(60, 90, 50, 99, 10) { GpuCore = 90 };
        Assert.Equal("fine", card.Verdict);
        Assert.Equal("hot", (card with { GpuLimit = 90 }).Verdict);
        Assert.Equal("fine", (card with { GpuLimit = 105 }).Verdict);
    }

    [Theory]
    [InlineData(86, 100, null)]
    [InlineData(86, 90, "temp.cpuLimit")]
    [InlineData(95, 100, "temp.cpuLimit")]
    [InlineData(86, null, "temp.cpuHigh")]
    [InlineData(80, null, null)]
    public void The_health_check_goes_by_it_too(double celsius, int? limit, string? key) => Assert.Equal(key, Volt.Desktop.Services.HealthFindings.HotNow(celsius, limit)?.Key);

    [Fact]
    public void Limits_of_cards_reach_the_right_device()
    {
        DeviceInfo[] devices = [new("cpu", DeviceKind.Cpu, "GeForce RTX 3070"), new("gpu-nvidia/0", DeviceKind.Gpu, "NVIDIA GeForce RTX 3070"), new("gpu-amd/0", DeviceKind.Gpu, "AMD Radeon(TM) Graphics")];
        var cards = TemperatureLimits.Match(devices, [("GeForce RTX 3070", 93), ("NVIDIA GeForce RTX 3070 Ti", 80)]); // older drivers leave the maker out
        Assert.Equal(["gpu-nvidia/0"], cards.Keys);
        var limits = new TemperatureLimits(90, cards);
        static MetricInfo M(string device, MetricRole role) => new(device + role, device, "x", MetricKind.Temperature, Units.Celsius, "T", role);
        Assert.Equal(93, limits.Of(M("gpu-nvidia/0", MetricRole.GpuTemperature)));
        Assert.Null(limits.Of(M("gpu-nvidia/0", MetricRole.GpuHotspot))); // the limit is not that of the hottest point
        Assert.Null(limits.Of(M("gpu-amd/0", MetricRole.GpuTemperature)));
        Assert.Equal(90, limits.Of(M("cpu", MetricRole.CpuTemperature)));
        var report = new HeatReport(80, 80, 90, 90, 5);
        Assert.Equal(93, limits.Apply(report, [M("gpu-nvidia/0", MetricRole.GpuTemperature)]).GpuLimit);
        Assert.Equal(double.NaN, limits.Apply(report, [M("gpu-nvidia/0", MetricRole.GpuTemperature), M("gpu-amd/0", MetricRole.GpuTemperature)]).GpuLimit);
        Assert.Equal(double.NaN, TemperatureLimits.Unknown.Apply(report, []).CpuLimit);
    }
}
