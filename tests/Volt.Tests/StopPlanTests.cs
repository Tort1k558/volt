using Volt.Core.Analysis;
using Volt.Core.Localization;
using Volt.Windows.Crashes;

namespace Volt.Tests;

/// <summary>A PC that goes off or freezes without a blue screen.</summary>
public class StopPlanTests
{
    private static readonly DateTime Now = new(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
    private static DateTime Local(int month, int day, int hour, int minute) => new DateTime(2026, month, day, hour, minute, 0, DateTimeKind.Local).ToUniversalTime();
    private static string File(string stamp) => $@"\\?\C:\WINDOWS\LiveKernelReports\WATCHDOG\WATCHDOG-{stamp}.dmp \\?\C:\WINDOWS\SystemTemp\WER-8127953-0.sysdata.xml";

    /// <summary>Reports of the development PC (AMD, Windows 11): 7029 events for 33 reports, all of them dated today.</summary>
    private static readonly (string, string)[] Real =
    [
        ("141", File("20261204-1847")), ("117", File("20261117-1639")), ("117", File("20261117-1141")), ("117", File("20261112-1451")), ("141", File("20261112-1450")), ("141", File("20261109-2034")),
        ("144", @"C:\WINDOWS\LiveKernelReports\USBXHCI-20261229-1435.dmp"), ("1cc", @"C:\WINDOWS\LiveKernelReports\ResourceTimeout-20261229-1435.dmp"),
    ];

    [Fact]
    public void Reports_filed_again_and_again_count_once_and_by_their_own_date()
    {
        var hangs = GraphicsHangs.Incidents(Enumerable.Repeat(Real, 200).SelectMany(r => r), [], Now.AddDays(-90));
        Assert.Equal([Local(11, 9, 20, 34), Local(11, 12, 14, 50), Local(11, 17, 11, 41), Local(11, 17, 16, 39), Local(12, 4, 18, 47)], hangs);
        Assert.Equal(2, GraphicsHangs.Incidents(Real, [], Local(11, 17, 12, 0)).Count);
        // The same incident in the other log of Windows.
        Assert.Single(GraphicsHangs.Incidents([Real[0]], [Local(12, 4, 18, 48)], default));
        Assert.Null(GraphicsHangs.TimeOf("WATCHDOG-20261399-9999.dmp"));
        Assert.Null(GraphicsHangs.TimeOf(""));
    }

    private static SuddenStop Stop(string kind, DateTime alive, double darkMinutes = 1) => new(alive.AddMinutes(darkMinutes + 0.2), kind) { AliveUtc = alive, BootUtc = alive.AddMinutes(darkMinutes) };

    /// <summary>The same PC: twice somebody pressed the power button a minute after the graphics card had hung. Volt sent him to test the memory.</summary>
    [Fact]
    public void The_power_button_after_a_hang_is_about_the_graphics_card()
    {
        var signs = new StopSigns { Hangs = GraphicsHangs.Incidents(Real, [], default) };
        var stops = signs.Explain([Stop("button", Local(12, 4, 18, 48)), Stop("button", Local(11, 9, 20, 35)), Stop("button", Local(11, 11, 14, 24)), Stop("power", Local(12, 23, 19, 31))]);
        Assert.Equal(["", "gpu", "", "gpu"], stops.Select(s => s.Clue));
        var gpu = CrashInvestigator.Build([], new CrashFacts { GraphicsHangs = signs.Hangs, HangStops = 2 }).Single();
        Assert.Equal("gpu", gpu.Id);
        Assert.Equal(["gpuHang", "gpuHangStop"], gpu.Evidence.Select(e => e.Key));
        Assert.Equal(signs.Hangs, gpu.TimesUtc);
    }

    [Fact]
    public void One_hang_in_three_months_accuses_nobody()
    {
        Assert.Empty(CrashInvestigator.Build([], new CrashFacts { GraphicsHangs = [Now] }));
        Assert.Single(CrashInvestigator.Build([], new CrashFacts { GraphicsHangs = [Now, Now.AddDays(-3)] }));
    }

    [Fact]
    public void The_log_is_asked_for_what_happened_around_an_end()
    {
        var at = Now.AddDays(-5);
        string Of(StopSigns signs, string kind = "power") => signs.Explain([Stop(kind, at)]).Single() is var s ? $"{s.Kind} {s.Clue}".Trim() : "";
        Assert.Equal("power", Of(new()));
        Assert.Equal("hung", Of(new() { Watchdog = [at.AddMinutes(1.5)] }, "restart"));
        Assert.Equal("heat", Of(new() { Heat = [at] }));
        Assert.Equal("power hardware", Of(new() { Hardware = [at.AddMinutes(2)] }));
        Assert.Equal("power", Of(new() { Hardware = [at.AddHours(2)], Watchdog = [at.AddDays(1)], Hangs = [at.AddHours(-3)] }));
        Assert.Equal("power battery", Of(new() { Power = [(at.AddHours(-3), true), (at.AddHours(-1), false)] }));
        Assert.Equal("power", Of(new() { Power = [(at.AddHours(-3), false), (at.AddHours(-1), true)] })); // plugged in again
        Assert.Equal("transition", Of(new() { Watchdog = [at.AddMinutes(1.5)] }, "transition"));
        Assert.Equal("heat", Of(new() { Heat = [at] }, "transition")); // it was shutting down because of the heat
    }

    [Fact]
    public void Switched_off_by_heat_is_an_end_even_though_windows_closed_properly()
    {
        var s = Assert.Single(new StopSigns { Heat = [Now.AddDays(-1)] }.Explain([]));
        Assert.Equal("heat", s.Kind);
        Assert.Equal("heat", StopPlan.Build([s], [], 0, Now).Single().Id);
    }

    private static LastMoments Moment(double power, double temperature = 70) => new(Now, temperature, 50, 60, 70, 90, 50, 50) { PowerEnd = power, PowerPeak = 320 };
    private static string[] Steps(IReadOnlyList<LastMoments> moments, int cut = 0) => [.. StopPlan.Build([Stop("power", Now.AddDays(-2)), Stop("restart", Now.AddDays(-9))], moments, cut, Now).Single().Steps.Select(s => s.Id)];

    [Fact]
    public void Without_a_trace_the_steps_divide_the_causes()
    {
        Assert.Equal(["stop.record", "stop.mains", "stop.defaults", "stop.load", "stop.swap"], Steps([]));
        // It went off under load already: no need to provoke it again.
        Assert.Equal(["stop.mains", "stop.defaults", "stop.limit", "stop.swap"], Steps([Moment(300)]));
        Assert.Equal(["stop.record", "stop.mains", "stop.defaults", "stop.limit", "stop.swap"], Steps([], cut: 1));
        Assert.Equal(["stop.mains", "stop.defaults", "stop.load", "stop.swap"], Steps([Moment(60)]));
        Assert.Equal("heat.clean", Steps([Moment(60, temperature: 99)])[0]);
    }

    [Fact]
    public void A_single_end_or_an_old_one_makes_no_plan()
    {
        Assert.Empty(StopPlan.Build([Stop("power", Now.AddDays(-2)), Stop("power", Now.AddDays(-200)), Stop("button", Now.AddDays(-3)), Stop("transition", Now.AddDays(-4))], [], 0, Now));
        Assert.Equal("off", StopPlan.Build([Stop("power", Now.AddDays(-2))], [], 1, Now).Single().Id); // during a test of Volt
        Assert.Equal("freeze", StopPlan.Build([Stop("hung", Now.AddDays(-2))], [], 0, Now).Single().Id);
    }

    [Fact]
    public void A_test_the_pc_did_not_survive_is_remembered()
    {
        var h = TestHistory.Read([new(Now, """{"errors":0,"interrupted":true,"profile":"full"}""")], [new(Now.AddDays(-1), """{"errors":3,"interrupted":true}"""), new(Now.AddDays(-2), """{"errors":0,"minutes":40}""")], null);
        Assert.Equal([Now, Now.AddDays(-1)], h.CutUtc);
        Assert.Equal((3L, (DateTime?)Now.AddDays(-2)), (h.MemoryErrors, h.LastPassUtc));
    }

    [Fact]
    public void Everything_that_can_be_said_has_a_text()
    {
        SuddenStop[] all = [Stop("power", Now.AddDays(-1)) with { Clue = "hardware" }, Stop("power", Now.AddDays(-2)), Stop("restart", Now.AddDays(-3)) with { Clue = "battery" }, Stop("button", Now.AddDays(-4)), Stop("hung", Now.AddDays(-5)), Stop("heat", Now.AddDays(-6))];
        var cards = StopPlan.Build(all, [Moment(300), Moment(60, 99)], 1, Now).Concat(StopPlan.Build(all, [], 0, Now)).Concat(CrashInvestigator.Build([], new CrashFacts { GraphicsHangs = [Now, Now], HangStops = 1 })).ToList();
        Assert.Equal(["battery", "freeze", "gpu", "heat", "off"], cards.Select(c => c.Id).Distinct().Order(StringComparer.Ordinal));
        var keys = cards.SelectMany(c => c.Evidence.Select(e => "inv.ev." + e.Key).Concat(c.Steps.SelectMany(s => new[] { "inv.step." + s.Id, $"inv.step.{s.Id}.why" })).Append("inv.suspect." + c.Id))
            .Concat(all.SelectMany(s => new[] { "stop." + s.Kind, $"stop.{s.Kind}.advice" })).Concat(new[] { "quick", "full", "long", "cpu", "cores", "gpu" }.Select(p => "stab.v.ok.advice." + p)).Distinct();
        foreach (string language in new[] { "en", "ru" })
        {
            var texts = Localizer.Load(language);
            Assert.All(keys, k => Assert.True(texts.ContainsKey(k), $"{language}: {k}"));
        }
    }
}
