using Volt.Bench;
using Volt.Core.Model;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.ViewModels;

namespace Volt.Tests;

/// <summary>"Has my PC become slower?" Only a difference larger than chance is one, and only fair runs are compared.</summary>
public class BenchCompareTests
{
    private static readonly DateTime Day = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    /// <param name="cpu">Speed of the processor tests; 1 = usual.</param>
    private static BenchReport Run(int day, double cpu = 1, double memory = 1, double gpu = 1, Action<BenchReport>? with = null, double spread = 0.02)
    {
        BenchResult T(string id, double median, bool higher = true) => new() { Id = id, Category = BenchScore.CategoryOf(id), Median = median, HigherIsBetter = higher, Samples = [median], Spread = spread };
        var r = new BenchReport
        {
            StartedUtc = Day.AddDays(day), LogicalProcessors = 16, VectorBits = 256, Runtime = ".NET 10.0.2",
            Results = [T("cpu.int.1t", 440 * cpu), T("cpu.fp.mt", 4600 * cpu), T("mem.read", 38 * memory), T("mem.latency", 100 / memory, higher: false), T("gpu.fp32", 9000 * gpu)],
            Snapshot = new()
            {
                Cpu = new() { Name = "Ryzen 7 5800X" }, Board = new() { BiosVersion = "1" }, Os = new() { Build = "26200.1" },
                RamModules = [new() { ConfiguredSpeed = 3600, CapacityBytes = 16L << 30 }, new() { ConfiguredSpeed = 3600, CapacityBytes = 16L << 30 }],
                Gpus = [new() { Name = "Card", DriverVersion = "1", DedicatedMemoryBytes = 8L << 30 }],
                Conditions = new() { OnAcPower = true, PowerPlan = "Balanced" },
            },
            Circumstances = new() { BackgroundCpu = 2, CpuMax = 70, CpuLimit = 90 },
        };
        with?.Invoke(r);
        return r;
    }

    private static readonly List<BenchReport> Calm = [Run(0), Run(1, 1.01, 0.99), Run(2, 0.99, 1.01), Run(3, 1.005, 1)];
    private static BenchDelta Of(BenchVerdict v, BenchCategory c) => v.Deltas.Single(d => d.Category == c);

    [Fact]
    public void The_first_run_is_compared_with_nothing()
    {
        Assert.Equal("first", BenchCompare.Of(Run(0), []).Key);
        Assert.Equal("first", BenchCompare.Of(Run(0), [Run(5)]).Key); // a later one is no earlier one
        var v = BenchCompare.Of(Run(0, with: r => r.Snapshot!.Conditions.OnAcPower = false), []);
        Assert.Equal("battery", Assert.Single(v.Reasons).Key);
    }

    [Fact]
    public void Chance_is_no_change() => Assert.Equal("same", BenchCompare.Of(Run(9, 0.98, 1.02, 0.98), Calm).Key);

    [Fact]
    public void Memory_that_lost_its_profile_is_found_with_the_reason()
    {
        var v = BenchCompare.Of(Run(9, memory: 0.8, with: r => { r.Snapshot!.RamModules.ForEach(m => m.ConfiguredSpeed = 2133); r.Snapshot.Board.BiosVersion = "2"; r.Snapshot.Gpus[0].DriverVersion = "2"; }), Calm);
        Assert.Equal(("slower", 4), (v.Key, v.Runs));
        Assert.Equal(-0.2, Of(v, BenchCategory.Memory).Change, 0.01); // latency counts the right way round
        Assert.Equal(BenchChange.Same, Of(v, BenchCategory.Cpu).Verdict);
        Assert.Equal(["memorySpeed", "bios"], v.Reasons.Select(r => r.Key)); // the driver of the card has nothing to do with it
        Assert.Equal(["3600", "2133"], v.Reasons[0].Args);
    }

    [Fact]
    public void Heat_and_other_programs_are_named()
    {
        var v = BenchCompare.Of(Run(9, cpu: 0.85, with: r => r.Circumstances = new() { CpuMax = 89, CpuLimit = 90, BackgroundCpu = 18, BackgroundProgram = "Updater" }), Calm);
        Assert.Equal(["heat", "background"], v.Reasons.Select(r => r.Key));
        Assert.Equal(["18", "Updater"], v.Reasons[1].Args);
        Assert.Equal("unknown", Assert.Single(BenchCompare.Of(Run(9, cpu: 0.85), Calm).Reasons).Key);
    }

    /// <summary>A laptop measured on its battery once: every run after it would look fast.</summary>
    [Fact]
    public void Unfair_runs_are_left_out_while_there_are_others()
    {
        var battery = Run(4, 0.6, 0.8, with: r => r.Snapshot!.Conditions.OnAcPower = false);
        var busy = Run(5, 0.7, with: r => r.Circumstances!.BackgroundCpu = 40);
        var other = Run(6, 2, with: r => r.Snapshot!.Cpu.Name = "Another processor");
        var method = Run(7, 2, with: r => r.MethodVersion++);
        var v = BenchCompare.Of(Run(9), [.. Calm, battery, busy, other, method]);
        Assert.Equal(("same", 4), (v.Key, v.Runs));
        Assert.Equal("faster", BenchCompare.Of(Run(9), [battery]).Key); // the only one there is
    }

    [Fact]
    public void A_restless_PC_needs_a_larger_difference()
    {
        List<BenchReport> restless = [Run(0, 1), Run(1, 1.12), Run(2, 0.9), Run(3, 1.02)];
        Assert.Equal("same", BenchCompare.Of(Run(9, 0.93), restless).Key);
        Assert.Equal("slower", BenchCompare.Of(Run(9, 0.93), Calm).Key);
        Assert.Equal("same", BenchCompare.Of(Run(9, 0.93, spread: 0.2), Calm).Key); // the run itself was uneven
        Assert.Equal("same", BenchCompare.Of(Run(9, 0.95), [Run(0)]).Key); // one run tells little
        Assert.Equal("slower", BenchCompare.Of(Run(9, 0.9), [Run(0)]).Key);
    }

    [Fact]
    public void Another_card_is_no_slower_or_faster_one()
    {
        var v = BenchCompare.Of(Run(9, gpu: 2, with: r => r.Snapshot!.Gpus[0].Name = "New card"), Calm);
        Assert.Equal("same", v.Key);
        Assert.DoesNotContain(v.Deltas, d => d.Category == BenchCategory.Gpu);
        Assert.Equal("driver", Assert.Single(BenchCompare.Of(Run(9, gpu: 0.9, with: r => r.Snapshot!.Gpus[0].DriverVersion = "2"), Calm).Reasons).Key);
    }

    [Fact]
    public void Old_records_without_circumstances_are_understood()
    {
        var old = System.Text.Json.JsonSerializer.Deserialize<BenchReport>(System.Text.Json.JsonSerializer.Serialize(Run(0, with: r => { r.Circumstances = null; r.Snapshot = null; })).Replace(",\"Circumstances\":null", ""))!;
        Assert.Null(old.Circumstances);
        Assert.Equal("slower", BenchCompare.Of(Run(9, 0.8), [old]).Key);
    }

    [Fact]
    public void Everything_has_words_and_exports_name_no_program()
    {
        var loc = Loc.Instance.Localizer;
        foreach (string key in new[] { "first", "same", "slower", "faster", "mixed" }) Assert.True(loc.Has("bench.verdict." + key));
        foreach (string key in new[] { "battery", "heat", "background", "backgroundUnknown", "plan", "memorySpeed", "memorySize", "bios", "driver", "windows", "runtime", "unknown" }) Assert.True(loc.Has("bench.why." + key), key);
        var pill = BenchmarkViewModel.PillOf(new(BenchCategory.Memory, -0.2, 0.03));
        Assert.Equal("warn", pill.Kind);
        Assert.Contains("20", pill.Text);
        foreach (var c in Enum.GetValues<BenchCategory>()) Assert.DoesNotContain("bench.", BenchmarkViewModel.PillOf(new(c, 0, 0.03)).Text);
        var r = Run(0, with: x => x.Circumstances!.BackgroundProgram = "Secret.exe");
        Assert.DoesNotContain("Secret", BenchmarkViewModel.ForExport(r));
        Assert.Equal("Secret.exe", r.Circumstances!.BackgroundProgram);
    }

    [Fact]
    public void A_short_disturbance_is_not_called_slower_and_a_real_one_is()
    {
        var run = Run(9, cpu: 0.8);
        Assert.Equal([BenchCategory.Cpu], BenchCompare.Doubtful(run, Calm));
        BenchCompare.TakeBetter(run, Run(9, cpu: 1.0, memory: 0.5));
        Assert.Equal("same", BenchCompare.Of(run, Calm).Key); // the memory was fine the first time, and that stays
        Assert.True(run.Repeated);

        var slow = Run(9, cpu: 0.8);
        BenchCompare.TakeBetter(slow, Run(9, cpu: 0.81));
        var v = BenchCompare.Of(slow, Calm);
        Assert.Equal("slower", v.Key);
        Assert.Equal(-0.19, Of(v, BenchCategory.Cpu).Change, 0.01);
    }

    [Fact]
    public void Nothing_is_measured_twice_without_need()
    {
        Assert.Empty(BenchCompare.Doubtful(Run(9), Calm));
        Assert.Empty(BenchCompare.Doubtful(Run(9, cpu: 1.3), Calm));
        Assert.Empty(BenchCompare.Doubtful(Run(0, cpu: 0.5), [])); // the first one
        Assert.Empty(BenchCompare.Doubtful(Run(9, cpu: 0.5, with: r => r.Cancelled = true), Calm));
    }

    [Fact]
    public void A_result_that_was_held_back_is_not_compared_with_others_without_a_word()
    {
        Assert.Equal("", CommunityPanel.Hindered(Run(0)));
        Assert.Equal(Loc.T("community.battery"), CommunityPanel.Hindered(Run(0, with: r => r.Snapshot!.Conditions.OnAcPower = false)));
        Assert.Equal(Loc.T("community.hindered"), CommunityPanel.Hindered(Run(0, with: r => r.Circumstances!.BackgroundCpu = 30)));
        Assert.Equal(Loc.T("community.hindered"), CommunityPanel.Hindered(Run(0, with: r => r.Circumstances!.CpuMax = 89)));
    }
}
