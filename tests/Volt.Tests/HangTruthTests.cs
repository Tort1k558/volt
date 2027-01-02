using System.Diagnostics;
using System.Runtime.InteropServices;
using Volt.Bench;
using Volt.Core.Localization;
using Volt.Core.Sampling;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.ViewModels;
using Volt.Gpu;
using Volt.Windows.Crashes;
using Volt.Windows.Inventory;
using Xunit.Abstractions;

namespace Volt.Tests;

/// <summary>
/// Planted faults in the graphics test, on the software adapter of Windows (WARP), and workers that hang. WARP shows whether Volt notices
/// and names a fault; it says nothing about how a real card or its driver behaves. Every case writes one line of the table.
/// </summary>
[Collection(LanguageCollection.Name)]
public class HangTruthTests(ITestOutputHelper output)
{
    private void Tell(string truth, string answer, double seconds) => output.WriteLine($"TRUTH {truth} | {answer} | {seconds:0.0} s");
    private static readonly StabilityProfile Card = new("gpu", "", TimeSpan.FromMinutes(1), false, false, true);

    private (GpuStressStatus Status, GpuStressStop Reason) Graphics(string truth, GpuStressTest test, string kind, string key, Action? started = null)
    {
        using var done = new ManualResetEventSlim();
        var reason = GpuStressStop.None;
        test.Stopped += r => { reason = r; done.Set(); };
        var clock = Stopwatch.StartNew();
        test.Start();
        started?.Invoke();
        Assert.True(done.Wait(TimeSpan.FromSeconds(90)), "the graphics test did not end");
        var s = test.Status();
        var said = Card.Evaluate(default, 0, reason, s.ComputeErrors + s.VramErrors);
        Tell("graphics: " + truth, $"{reason}, {said.Key}, {s.ComputeErrors} wrong results, {s.ComputePasses} passes", clock.Elapsed.TotalSeconds);
        Assert.Equal((kind, key), said);
        return (s, reason);
    }
    private static GpuStressTest Test(string damage = "", double seconds = 60, Func<double?>? temperature = null, Action<long>? before = null, double hang = 60) =>
        new(GpuDevice.SoftwareAdapter()!, new GpuStressOptions { Vram = false, Duration = TimeSpan.FromSeconds(seconds), HangLimit = TimeSpan.FromSeconds(hang) }, temperature) { Damage = damage, WorkGroups = 16, BeforePass = before };

    [Theory]
    [InlineData("compute", "a wrong result in every pass")]
    [InlineData("once", "a wrong result in the third pass only")]
    public void A_wrong_result_is_found_also_when_it_comes_once(string damage, string truth)
    {
        using var test = Test(damage);
        Assert.True(Graphics(truth, test, "bad", "gpuErrors").Status.ComputeErrors > 0);
    }

    [Fact]
    public void A_device_that_is_lost_in_the_middle_is_a_reset_of_the_driver()
    {
        using var test = Test("lost");
        Assert.Equal(GpuStressStop.DeviceLost, Graphics("the device is lost after two passes", test, "bad", "driver").Reason);
    }

    /// <summary>A call to the driver that never comes back: the check stayed "running", and nobody looked at the temperature any more.</summary>
    [Fact]
    public void A_frame_that_never_ends_ends_the_check()
    {
        using var never = new ManualResetEventSlim();
        Thread? stuck = null;
        var test = Test(hang: 2, before: pass => { if (pass == 3) { stuck = Thread.CurrentThread; never.Wait(); } });
        try
        {
            Assert.Equal(GpuStressStop.Hung, Graphics("a frame never ends", test, "warn", "hungGpu").Reason);
            Assert.True(LostWorkers.Any); // no second test on top of it
            var clock = Stopwatch.StartNew();
            test.Dispose();
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5)); // the window calls it
        }
        finally { never.Set(); }
        Assert.True(stuck!.Join(TimeSpan.FromSeconds(30))); // and when it does come back, nothing falls over
    }

    [Fact]
    public void Stopped_by_heat_by_hand_or_without_a_temperature()
    {
        double t = 60;
        using (var hot = Test(temperature: () => t += 10)) Assert.True(Graphics("too hot", hot, "warn", "hot").Status.TemperatureSeen);
        int asked = 0;
        using (var silent = new GpuStressTest(GpuDevice.SoftwareAdapter()!, new GpuStressOptions { Vram = false, Duration = TimeSpan.FromSeconds(60) }, () => asked++ < 2 ? 50 + asked : null) { WorkGroups = 16 }) Graphics("the temperature falls silent", silent, "warn", "sensor");
        using (var hand = Test()) Graphics("stopped by hand", hand, "info", "stopped", () => { Thread.Sleep(1500); hand.Stop(); });
        using (var blind = Test(seconds: 2)) Assert.False(Graphics("sound, temperature unknown", blind, "ok", "ok").Status.TemperatureSeen);
    }

    // ---- the memory test ----
    [Fact]
    public void A_memory_test_whose_worker_hangs_ends_and_gives_back_only_what_is_free()
    {
        using var never = new ManualResetEventSlim();
        using var back = new ManualResetEventSlim();
        int turn = 0;
        string reason = "";
        using var done = new ManualResetEventSlim();
        var test = new MemoryTest(new MemoryTestOptions { Share = 0.9, Threads = 2, HangLimit = TimeSpan.FromSeconds(3) })
        {
            Working = block => { if (block == 1 && Interlocked.Increment(ref turn) == 1) never.Wait(); },
        };
        test.Stopped += r => { reason = r; done.Set(); };
        var clock = Stopwatch.StartNew();
        test.Start(230L << 20); // three blocks
        var blocks = test.Blocks;
        Assert.True(done.Wait(TimeSpan.FromSeconds(60)), "the memory test did not end");
        Tell("memory: a worker hangs", reason, clock.Elapsed.TotalSeconds);
        Assert.Equal("hung", reason);
        Assert.True(LostWorkers.Any);
        clock.Restart();
        test.Dispose();
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5));
        // The block of the hanging worker is still there, the others are gone.
        Assert.Equal([false, true, false], blocks.Select(b => Taken(b.Ptr)));
        never.Set(); // it wakes up, writes into its block to the end, and gives it back itself
        Assert.True(SpinWait.SpinUntil(() => !Taken(blocks[1].Ptr), TimeSpan.FromSeconds(30)));
    }

    [StructLayout(LayoutKind.Sequential)] private struct Region { public nint Base, AllocationBase; public uint Protect; public ushort Partition; public nuint Size; public uint State, Protection, Type; }
    [DllImport("kernel32.dll")] private static extern nuint VirtualQuery(nint address, out Region region, nuint size);
    /// <summary>Only asked about right after the end of the test, before anybody else gets the same place.</summary>
    private static bool Taken(nint address) => VirtualQuery(address, out var r, (nuint)Marshal.SizeOf<Region>()) != 0 && r.State == 0x1000 && r.AllocationBase == address && r.Size >= 32u << 20;

    // ---- what is said ----
    private static IReadOnlyList<StabilityProfile> Profiles =>
    [
        new("full", "", TimeSpan.FromMinutes(15), true, true, true), new("jumps", "", TimeSpan.FromMinutes(10), true, false, true, jumps: true),
        new("gpu", "", TimeSpan.FromMinutes(15), false, false, true), new("cores", "", TimeSpan.FromMinutes(20), true, false, false, oneCore: true),
    ];

    private static void InBoth(Action<string, Dictionary<string, StabilityVerdict>> test)
    {
        string before = Loc.Instance.Language;
        try { foreach (string l in Localizer.Languages) { Loc.Instance.SetLanguage(l); test(l, StabilityExamples.All(Profiles).ToDictionary(x => x.Name, x => StabilityVerdict.Of(x.End))); } }
        finally { Loc.Instance.SetLanguage(before); }
    }

    [Fact]
    public void Only_a_check_that_ended_without_errors_looks_like_passed() => InBoth((l, all) =>
    {
        foreach (var (name, v) in all)
        {
            Assert.Equal(name.StartsWith("ok", StringComparison.Ordinal), v.Kind == "ok");
            Assert.True(v.Title.Length <= 70 && v.Text.Length <= 210 && v.Advice.Length <= 330, $"{l} {name}: {v.Title.Length}, {v.Text.Length}, {v.Advice.Length}");
            Assert.DoesNotMatch(@"\{\d|stab\.|gpustress\.|  ", v.Title + v.Text + v.Advice);
        }
        Assert.Contains("32", all["ok"].Text); // of how much
        Assert.Equal(Loc.T("stab.v.battery"), all["ok-battery"].Advice); // not "a good sign" as well
        Assert.Contains("12", all["ok"].Text);
        Assert.NotEqual(all["ok"].Text, all["ok-blind"].Text);
        Assert.Contains(Loc.T("stab.comp.gpu").ToLower(Loc.Instance.Localizer.Culture), all["ok-blind-both"].Text);
        Assert.Equal(Loc.T("stab.v.hungGpu"), all["hung-gpu"].Title);
        Assert.Equal(("warn", Loc.T("stab.v.unproved")), (all["unproved"].Kind, all["unproved"].Title));
        Assert.Contains(Loc.T("settings.problem"), all["unproved"].Advice); // the button is called so
        Assert.DoesNotContain(Loc.T("stress.noErrors"), StressViewModel.Found(0, ended: false));
    });

    [Fact]
    public void The_way_into_the_BIOS_keeps_its_note()
    {
        try { DriveEncryption.Assumed = true; Assert.EndsWith(Loc.T("bios.bitlocker"), StabilityVerdict.Of(StabilityExamples.All(Profiles).First(x => x.Name == "memory-errors").End).Advice); }
        finally { DriveEncryption.Assumed = null; }
    }

    [Fact]
    public void Where_every_day_was_counted_it_is_said()
    {
        string Said(string name) => CrashAnswer.Of(CrashExamples.All().First(x => x.Name == name).Case, true, _ => { }, _ => { }).MoreText;
        Assert.Contains(Loc.T("crash.a.everyDay"), Said("done-everyday"));
        Assert.DoesNotContain(Loc.T("crash.a.everyDay"), Said("done-waiting"));
        var day = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        Assert.False(CrashInvestigator.Judge([day], day.AddDays(1), day.AddDays(9), _ => 3).EveryDay);
    }
}
