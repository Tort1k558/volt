using Volt.Core.Analysis;
using Volt.Core.Model;
using Volt.Core.Sampling;
using Volt.Core.Testing;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.ViewModels;

namespace Volt.Tests;

/// <summary>
/// What limits a graphics card, for causes that are known. ALL COURSES ARE MADE UP: the servers have no graphics card. They go through the
/// same rules as real ones, both for the page of the card and for a recorded game.
/// </summary>
[Collection(LanguageCollection.Name)]
public class GpuTruthTests(Xunit.Abstractions.ITestOutputHelper output)
{
    /// <param name="Load">Of the card, in percent.</param>
    /// <param name="Thread">Busiest thread of the game.</param>
    /// <param name="Others">Processor time of other programs, percent of the whole.</param>
    private readonly record struct Moment(double Load, double Heat, double Watts, double Clock, double Cpu, double Thread, double Others = 3, double Vram = 60);
    private const double HeatLimit = 90, PowerLimit = 220;
    private static readonly DeviceInfo Card = new("gpu", DeviceKind.Gpu, "NVIDIA GeForce RTX 3070");

    private static (string Page, string Game, StutterPanel Panel) Look(Func<int, Moment> at, double frame, double cpuMs, double gpuMs, double varies = 0.15, int seconds = 600)
    {
        var roles = new[] { MetricRole.GpuLoad, MetricRole.GpuTemperature, MetricRole.GpuPower, MetricRole.GpuFrequency, MetricRole.CpuLoadTotal, MetricRole.GpuMemoryUsed, MetricRole.GpuMemoryTotal };
        var metrics = roles.Select(r => new MetricInfo("m" + r, r == MetricRole.CpuLoadTotal ? "cpu" : "gpu", r.ToString(), MetricKind.Other, "", "made up", r)).ToList();
        var b = new SessionBuilder([Card, new("cpu", DeviceKind.Cpu, "CPU")], metrics);
        var start = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var activity = new List<ActivitySample>();
        var live = new LiveValue[metrics.Count];
        for (int i = 0; i < seconds; i++)
        {
            var m = at(i);
            double[] v = [m.Load, m.Heat, m.Watts, m.Clock, m.Cpu, m.Vram * 80, 8000];
            b.AddFrame(i * 1000L, start.AddSeconds(i));
            for (int k = 0; k < v.Length; k++)
            {
                b.AddReading(k, i * 1000L, v[k], SampleStatus.Ok);
                double most = Math.Max(v[k], i == 0 ? v[k] : live[k].Max);
                live[k] = new(v[k], SampleStatus.Ok, true, v[k], v[k], most, i + 1, start.AddSeconds(i));
            }
            activity.Add(new(i * 1000, 1000, Math.Max(0, m.Cpu - m.Others), m.Thread, 0, 0, m.Others, "render.exe", m.Others));
        }
        var data = b.Build(new SessionInfo { Name = "made up", StartedUtc = start, PeriodMs = 1000, Status = SessionStatus.Completed });
        var random = new Random(3);
        var frames = new List<FrameTiming>();
        for (double t = 0; t < seconds * 1000;) { double k = 1 - varies + random.NextDouble() * varies * 2; frames.Add(new(t, frame * k, cpuMs * k, gpuMs * k)); t += frame * k; }
        var facts = GpuFacts.Of(Card, metrics, live, HeatLimit, (PowerLimit, PowerLimit)) with { Course = GpuCourse.Of(data, "gpu", HeatLimit, PowerLimit) };
        var limits = BottleneckAnalyzer.Analyze(data, frames, activity);
        return (facts.Verdict, limits.Main.ToString(), new StutterPanel(StutterReport.Empty, [], limits, []));
    }

    /// <summary>name, what the page has to say about the card, what limited the game.</summary>
    public static TheoryData<string, string, string> Cases => new()
    {
        { "power limit", "power", "Gpu" },
        { "heat limit", "heat", "Gpu" },
        { "the card is fully busy below its limits", "room", "Gpu" },
        { "the sensor shows 88 %, the frames are all graphics work", "waits|room", "Gpu" },
        { "processor too slow for the card", "waits", "CpuThread" },
        { "another program takes the processor", "waits", "CpuElsewhere" },
        { "video memory full", "waits", "VideoMemory" },
        { "frame limiter", "waits", "Other" },
        { "frame limiter, and the card clocks down until it is busy", "room", "Other" },
        { "only the desktop, with a window opened now and then", "idle", "Other" },
        { "a film on the second monitor, nothing else", "waits|idle", "Other" },
        { "one peak of power while a game waits for the processor", "waits", "CpuThread" },
        { "a game on the card, with a hot minute", "heat", "Gpu" },
    };

    private static (string Page, string Game, StutterPanel Panel) Made(string name) => name switch
    {
        "power limit" => Look(i => new(99, 76, 214 + i % 5, 1850, 45, 60), 12, 6, 11.8),
        "heat limit" => Look(i => new(99, 89.2, 170, 1500, 45, 60), 14, 6, 13.8),
        "the card is fully busy below its limits" => Look(_ => new(99, 70, 150, 1900, 45, 60), 12, 6, 11.8),
        "the sensor shows 88 %, the frames are all graphics work" => Look(i => new(86 + i % 5, 70, 180, 1900, 45, 62), 12, 6, 11.7),
        "processor too slow for the card" => Look(_ => new(55, 62, 110, 1900, 38, 97), 11, 10.8, 6),
        "another program takes the processor" => Look(_ => new(50, 60, 105, 1900, 98, 55, Others: 62), 18, 17, 7),
        "video memory full" => Look(_ => new(70, 65, 140, 1900, 45, 62, Vram: 99), 16, 9, 11),
        "frame limiter" => Look(_ => new(45, 58, 90, 1900, 25, 32), 16.7, 16.4, 6, varies: 0.01),
        "frame limiter, and the card clocks down until it is busy" => Look(i => i < 30 ? new(99, 70, 200, 1900, 45, 60) : new(97, 52, 70, 900, 25, 32), 16.7, 16.4, 15.5, varies: 0.01),
        "only the desktop, with a window opened now and then" => Look(i => i % 60 == 0 ? new(95, 45, 90, 1800, 12, 20) : new(3, 42, 20, 300, 6, 5), 16.7, 2, 1),
        "a film on the second monitor, nothing else" => Look(i => new(32 + i % 4, 48, 45, 900, 8, 12), 41.7, 3, 4, varies: 0.01),
        "one peak of power while a game waits for the processor" => Look(i => i == 300 ? new(99, 62, 219, 1900, 38, 97) : new(55, 62, 110, 1900, 38, 97), 11, 10.8, 6),
        _ => Look(i => i is > 300 and < 360 ? new(99, 89.5, 180, 1500, 45, 60) : new(99, 78, 190, 1800, 45, 60), 12, 6, 11.8),
    };

    [Theory, MemberData(nameof(Cases))]
    public void The_right_limit_is_named(string name, string page, string game)
    {
        var (saidPage, saidGame, panel) = Made(name);
        output.WriteLine($"TRUTH {name}: page {saidPage} ({page}), game {saidGame} ({game}): {panel.LimitTitle}");
        Assert.Equal(game, saidGame);
        Assert.Contains(saidPage, page.Split('|'));
    }

    [Fact]
    public void Who_took_the_processor_is_named_and_nobody_buys_a_new_one()
    {
        var panel = Made("another program takes the processor").Panel;
        Assert.Contains("render", panel.LimitAdvice);
        Assert.Equal(Loc.T("oc.weak.limit.cpuElsewhere.title"), panel.LimitTitle);
        var own = Made("processor too slow for the card").Panel;
        Assert.Equal(Loc.T("oc.weak.limit.cpu.detail"), own.LimitAdvice);
    }

    /// <summary>Overclocking in the BIOS is no advice for somebody who asks why a game is slow.</summary>
    [Fact]
    public void The_advice_can_be_followed_and_harms_nothing()
    {
        string before = Loc.Instance.Language;
        try
        {
            foreach (string l in Volt.Core.Localization.Localizer.Languages)
            {
                Loc.Instance.SetLanguage(l);
                foreach (string key in new[] { "gpu", "cpu", "vram", "ram", "other", "elsewhere" })
                    Assert.DoesNotMatch("(?i)precision boost|\\bPBO\\b|timings|тайминг|power limit|лимит мощности|буст", Loc.T($"oc.weak.limit.{key}.detail"));
                foreach (string v in new[] { "waits", "idle" }) Assert.NotEqual($"gpu.state.{v}.text", Loc.T($"gpu.state.{v}.text"));
                foreach (Limiter limit in Enum.GetValues<Limiter>()) Assert.NotEqual("oc.limiter." + limit, Loc.T("oc.limiter." + limit));
            }
        }
        finally { Loc.Instance.SetLanguage(before); }
    }

    /// <summary>After the PC has slept or without the recording of the last half hour there is no course; then the highest values have to do.</summary>
    [Fact]
    public void Without_a_course_the_old_rules_stay()
    {
        var facts = new GpuFacts("x") { Temperature = 50, Hottest = 75, Limit = 93, Power = 20, MostPower = 218, PowerLimit = 220, MostLoad = 99 };
        Assert.Equal("power", facts.Verdict);
        Assert.Equal("idle", (facts with { Course = new(10, 5, 0, 5) }).Verdict);
        Assert.Equal("heat", (facts with { Course = new(600, 500, 60, 400) }).Verdict); // heat comes first: it is the one somebody can change
        Assert.Equal("partly", (facts with { Limit = null, PowerLimit = null, Course = new(600, 500, 0, 0) }).Verdict);
    }
}
