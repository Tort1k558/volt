using Volt.Core.Analysis;
using Volt.Core.Model;
using Volt.Core.Sampling;
using Volt.Storage;

namespace Volt.Tests;

/// <summary>
/// PCs of which it is known what makes them hot or loud. The courses are made up, go second by second through the recorder and the
/// database as in the program, and come back from there.
/// </summary>
public class KnownHeatTests
{
    private static readonly (string Key, string Device, DeviceKind Kind, MetricRole Role)[] Sensors =
    [
        ("cpu/t", "cpu", DeviceKind.Cpu, MetricRole.CpuTemperature), ("cpu/l", "cpu", DeviceKind.Cpu, MetricRole.CpuLoadTotal),
        ("gpu/t", "gpu", DeviceKind.Gpu, MetricRole.GpuTemperature), ("gpu/l", "gpu", DeviceKind.Gpu, MetricRole.GpuLoad),
    ];

    /// <param name="at">Temperature and load of the processor, then of the card, by the second.</param>
    private static HeatReport Recorded(Func<int, (double Cpu, double Load, double Gpu, double Card)> at, int seconds, double cpuLimit)
    {
        string dir = Path.Combine(Path.GetTempPath(), "volt-heat-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var db = VoltDatabase.Open(dir);
            using var recorder = new SessionRecorder(db);
            var start = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
            recorder.Start(new SessionInfo { Name = "heat", StartedUtc = start, PeriodMs = 1000 }, [new("cpu", DeviceKind.Cpu, "CPU"), new("gpu", DeviceKind.Gpu, "GPU")],
                [.. Sensors.Select(s => new MetricInfo(s.Key, s.Device, s.Key, s.Role is MetricRole.CpuLoadTotal or MetricRole.GpuLoad ? MetricKind.Load : MetricKind.Temperature, "", "test", s.Role))], VoltDatabase.KindBackground);
            long id = recorder.SessionId;
            for (int s = 0; s < seconds; s++)
            {
                var (cpu, load, gpu, card) = at(s);
                recorder.OnFrame(new Frame { Utc = start.AddSeconds(s), OffsetMs = s * 1000L, Readings = [new(0, cpu, SampleStatus.Ok), new(1, load, SampleStatus.Ok), new(2, gpu, SampleStatus.Ok), new(3, card, SampleStatus.Ok)] });
            }
            recorder.Stop();
            var data = db.LoadSession(id)!;
            Assert.Equal(seconds, data.FrameOffsetsMs.Length);
            return HeatReport.Of(data, 16) with { CpuLimit = cpuLimit, GpuLimit = 90 };
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { /* the database closes a moment later */ } }
    }

    private static BusyProgram P(string name, double cpu, double one) => new(name, cpu, one, 1, 1) { OneCore = one };
    private static HeatWork Now(double cpu, BusyProgram[]? programs = null, GpuUser[]? cards = null, string[]? fans = null, int least = 5) => new(cpu, programs ?? [], cards ?? [], fans ?? [], least);
    private static double Noise(int s) => 1.5 * Math.Sin(s * 0.7);

    /// <summary>name, what the sensors saw, who works now, and the right answer: cause and who.</summary>
    public static TheoryData<string, string, string> Cases => new()
    {
        { "one program with a constant load", "program", "backup.exe" }, { "a hanging task keeps one core of sixteen", "core", "updater.exe" }, { "many programs", "many", "" },
        { "a miner on the graphics card", "card", "helper" }, { "a game heats the card to its limit", "card", "game" }, { "dust: hot without work", "restHot", "" },
        { "dust: hot without work, and a browser was opened just now", "restHot", "" }, { "a fan that stands still", "fan", "CPU Fan" }, { "power plan never lowers the clock", "plan", "" },
        { "the game has ended, a browser is open", "limit", "" }, { "card at its limit, a program computes", "hot", "" }, { "at the limit by one program", "program", "encoder.exe" }, { "cool and nobody works", "idle", "" },
    };

    private static (HeatReport Report, HeatWork Work) Situation(string name) => name switch
    {
        "one program with a constant load" => (Recorded(s => (72 + Noise(s), 27, 45, 2), 900, 95), Now(27, [P("backup.exe", 24, 2), P("chrome.exe", 1, 0.1)])),
        "a hanging task keeps one core of sixteen" => (Recorded(s => (74 + Noise(s), 9, 44, 1), 900, 95), Now(9, [P("updater.exe", 6.2, 1), P("chrome.exe", 1.5, 0.2)])),
        "many programs" => (Recorded(s => (76 + Noise(s), 45, 45, 4), 900, 95), Now(45, [.. Enumerable.Range(0, 8).Select(i => P($"tool{i}.exe", 5, 0.5))])),
        "a miner on the graphics card" => (Recorded(s => (52, 5, 78 + Noise(s), 97), 900, 95), Now(5, [P("helper.exe", 1, 0.2)], [new("helper", 97, 3000)])),
        "a game heats the card to its limit" => (Recorded(s => (70, 35, 89 + Noise(s) / 5, 98), 900, 95), Now(35, [P("game.exe", 30, 1)], [new("game", 97, 8000)])),
        "dust: hot without work" => (Recorded(s => (78 + Noise(s), 3, 40, 1), 900, 95), Now(3, [P("chrome.exe", 1, 0.1)])),
        "dust: hot without work, and a browser was opened just now" => (Recorded(s => (78 + Noise(s), s < 880 ? 3 : 30, 40, 1), 900, 95), Now(30, [P("chrome.exe", 26, 0.9)])),
        "a fan that stands still" => (Recorded(s => (Math.Min(96, 50 + s / 8.0), 30, 40, 1), 900, 95), Now(30, [P("chrome.exe", 20, 1)], fans: ["CPU Fan"])),
        "power plan never lowers the clock" => (Recorded(s => (66 + Noise(s), 4, 40, 1), 900, 95), Now(4, [P("chrome.exe", 1, 0.1)], least: 100)),
        "the game has ended, a browser is open" => (Recorded(s => s < 600 ? (94.5, 85, 75, 97) : (55, 20, 50, 3), 900, 95), Now(18, [P("chrome.exe", 16, 0.9)])),
        "card at its limit, a program computes" => (Recorded(s => (70, 30, 89.5, 95), 900, 95), Now(30, [P("encoder.exe", 28, 1)])),
        "at the limit by one program" => (Recorded(s => (94.5, 92, 45, 2), 900, 95), Now(92, [P("encoder.exe", 88, 1)])),
        _ => (Recorded(s => (45, 3, 38, 1), 900, 95), Now(3, [P("chrome.exe", 1, 0.1)])),
    };

    [Theory, MemberData(nameof(Cases))]
    public void The_right_one_is_named(string name, string answer, string who)
    {
        var (report, work) = Situation(name);
        var cause = HeatCause.Of(report, work);
        // Without a cause the answer is what the temperatures say.
        Assert.Equal((answer, who), (cause.Key.Length > 0 ? cause.Key : report.Verdict, cause.Key == "many" ? "" : cause.Program?.Name ?? cause.Card?.Name ?? cause.Fan));
    }

    [Fact]
    public void Without_sensors_a_busy_program_is_named_all_the_same()
    {
        var blind = new HeatReport(double.NaN, double.NaN, 27, double.NaN, 0);
        Assert.Equal("none", blind.Verdict);
        Assert.Equal("program", HeatCause.Of(blind, Now(27, [P("backup.exe", 24, 2)])).Key);
        Assert.Equal("", HeatCause.Of(blind, HeatWork.Nothing).Key);
    }
}
