using Volt.Core.Diagnostics;
using Volt.Core.Model;
using Volt.Core.Sampling;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.Services;
using Volt.Desktop.ViewModels;
using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>
/// One hot second while Windows starts stood on Home for three hours. Only what lasts is heat, for the processor, the graphics card and
/// the drives alike, and it leaves when it is over.
/// </summary>
public class LastingHeatTests
{
    private static readonly MetricInfo Cpu = new("cpu/t", "cpu", "CPU", MetricKind.Temperature, "°C", "test", MetricRole.CpuTemperature),
        Card = new("gpu/h", "gpu", "Hot Spot", MetricKind.Temperature, "°C", "test", MetricRole.GpuHotspot),
        Drive = new("disk/t", "disk", "Temperature", MetricKind.Temperature, "°C", "test", MetricRole.DiskTemperature),
        DriveLimit = new("disk/l", "disk", DriveHeat.LimitSensor, MetricKind.Temperature, "°C", "test");

    /// <summary>One value a second, written the way the sampler does it.</summary>
    private static List<HealthItem> After(IReadOnlyList<(MetricInfo Metric, double[] Course)> all, bool driver = true)
    {
        var metrics = all.Select(a => a.Metric).ToList();
        long now = 0;
        var store = new LiveStore { Clock = () => now };
        store.Configure(metrics, 1000);
        for (int s = 0; s < all.Max(a => a.Course.Length); s++)
        {
            now = s * 10_000_000L;
            store.Append(new Frame { Utc = DateTime.UtcNow, OffsetMs = s * 1000, Readings = [.. all.Select((a, i) => double.IsNaN(a.Course[s]) ? new Reading(i, double.NaN, SampleStatus.AccessDenied) : new Reading(i, a.Course[s], SampleStatus.Ok))] }, 1000);
        }
        return HealthFindings.Heat(metrics, store.Snapshot(), store.GetWindow, [new("disk", DeviceKind.Storage, "SSD"), new("gpu", DeviceKind.Gpu, "Card")], limit: 95, sensors: true, driver, arm: false);
    }
    private static double[] Course(params (int Seconds, double Celsius)[] parts) => [.. parts.SelectMany(p => Enumerable.Repeat(p.Celsius, p.Seconds))];

    public static TheoryData<string> Parts => ["cpu", "gpu", "disk"];
    private static List<HealthItem> Of(string part, params (int Seconds, bool Hot)[] parts)
    {
        var (metric, hot, cool) = part switch { "cpu" => (Cpu, 95d, 60d), "gpu" => (Card, 104d, 70d), _ => (Drive, 78d, 50d) };
        var course = Course([.. parts.Select(p => (p.Seconds, p.Hot ? hot : cool))]);
        List<(MetricInfo, double[])> all = [(metric, course), (DriveLimit, Course((course.Length, 76)))];
        if (part != "cpu") all.Add((Cpu, Course((course.Length, 50))));
        return After(all);
    }

    [Theory]
    [MemberData(nameof(Parts))]
    public void A_peak_while_starting_is_silent(string part)
    {
        Assert.Empty(Of(part, (4, true))); // all there is so soon after the start
        Assert.Empty(Of(part, (3, false), (12, true), (40, false)));
        Assert.Empty(Of(part, (50, true))); // too little history: nothing is claimed
    }

    [Theory]
    [MemberData(nameof(Parts))]
    public void A_minute_is_told(string part)
    {
        var item = Assert.Single(Of(part, (20, false), (70, true)));
        Assert.Equal(HealthLevel.Warning, item.Level);
        Assert.StartsWith("temp.", item.Key, StringComparison.Ordinal);
        Assert.Single(Of(part, (35, true), (10, false), (35, true))); // with a breath in between
    }

    [Theory]
    [MemberData(nameof(Parts))]
    public void Cooled_down_it_is_gone(string part)
    {
        Assert.Single(Of(part, (120, true), (20, false))); // a short rest is not the end
        Assert.Empty(Of(part, (120, true), (65, false)));
    }

    /// <summary>A processor that touches its limit for two of ten seconds: the line came and went all the time, and the list of checks was built anew each time.</summary>
    [Theory]
    [InlineData(0.2)]
    [InlineData(0.3)]
    public void Around_the_limit_it_does_not_flicker(double duty)
    {
        long now = 0;
        int changes = 0;
        HashSet<string> told = [];
        var store = new LiveStore { Clock = () => now };
        store.Configure([Cpu], 1000);
        var random = new Random(3);
        for (int s = 0; s < 3600 + 90; s++)
        {
            now = s * 10_000_000L;
            bool hot = s < 3600 && (s % 10 < duty * 10 ? random.NextDouble() < 0.97 : random.NextDouble() < 0.03);
            store.Append(new Frame { Utc = DateTime.UtcNow, OffsetMs = s * 1000, Readings = [new Reading(0, hot ? 94 : 85, SampleStatus.Ok)] }, 1000);
            HashSet<string> next = [.. HealthFindings.Heat([Cpu], store.Snapshot(), store.GetWindow, [], 95, true, true, false, told).Select(i => i.Key + "|" + string.Join('|', i.Args))];
            if (!next.SetEquals(told)) changes++;
            told = next;
        }
        Assert.InRange(changes, 0, 2); // it comes once and goes once
        Assert.Empty(told); // and it does go
    }

    [Fact]
    public void One_missed_reading_is_no_cooling()
    {
        static List<HealthItem> Of(SampleStatus status, int missed)
        {
            double[] v = [.. Enumerable.Repeat(97d, 200), .. Enumerable.Repeat(double.NaN, missed)];
            return HealthFindings.Heat([Cpu], [new LiveValue(double.NaN, status, true, 97, 97, 97, 200, DateTime.UtcNow)], _ => ([.. Enumerable.Range(0, v.Length).Select(i => i * 1000L)], v), [], 95, true, true, false);
        }
        Assert.Equal("temp.cpuLimit", Assert.Single(Of(SampleStatus.ReadError, 1)).Key); // it said "temperature not checked" instead
        Assert.Equal(["cpuheat"], HealthOrder.UncheckedOf(Assert.Single(Of(SampleStatus.ReadError, 70)))); // silent for a minute: now it is
        Assert.Equal(["cpuheat"], HealthOrder.UncheckedOf(Assert.Single(Of(SampleStatus.Stale, 1))));
    }

    /// <summary>The server on my picture: 72 °C at rest, 76 is where the drive calls itself hot.</summary>
    [Fact]
    public void A_drive_below_its_own_limit_is_not_hot()
    {
        Assert.Empty(After([(Drive, Course((200, 72))), (DriveLimit, Course((200, 76))), (Cpu, Course((200, 50)))]));
        Assert.Equal("temp.diskLimit", Assert.Single(After([(Drive, Course((200, 76))), (DriveLimit, Course((200, 76))), (Cpu, Course((200, 50)))])).Key);
        Assert.Equal("temp.diskHigh", Assert.Single(After([(Drive, Course((200, 62))), (Cpu, Course((200, 50)))])).Key); // one that tells no limit
    }

    /// <summary>Home said "not checked: temperatures" next to the temperature of a drive.</summary>
    [Fact]
    public void Only_the_processor_is_named_when_only_the_processor_is_silent()
    {
        var items = After([(Cpu, Course((200, double.NaN))), (Drive, Course((200, 78))), (DriveLimit, Course((200, 76)))], driver: false);
        Assert.Equal(["temp.diskLimit", "temp.unavailable"], items.Select(i => i.Key).Order(StringComparer.Ordinal));
        string[] left = [.. items.SelectMany(HealthOrder.UncheckedOf)];
        Assert.Equal(["cpuheat"], left);
        Assert.Contains(Loc.T("health.check.cpuheat"), HealthRow.Words(left));
    }

    /// <summary>The finding stays for as long as the heat does; a number from its beginning would soon be wrong.</summary>
    [Fact]
    public void The_finding_names_the_limit_and_no_present_value()
    {
        string title = new HealthRow(Assert.Single(After([(Cpu, Course((90, 94)))]))).Title;
        Assert.Contains("95", title);
        Assert.DoesNotContain("94", title);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void What_has_one_cause_is_told_in_one_place(bool limited)
    {
        HealthItem[] items = [new("system", "access.admin", HealthLevel.NotChecked, HealthCheck.Named("cpuheat", "drives")), new("memory", "ram.channels", HealthLevel.NotChecked)];
        var (rights, others) = OverviewViewModel.Split(items, limited);
        Assert.Equal(limited ? ["cpuheat", "drives"] : Array.Empty<string>(), rights);
        Assert.Equal(limited ? ["channels"] : ["cpuheat", "drives", "channels"], others);
    }
}
