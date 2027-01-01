using Volt.Desktop.Infrastructure;
using Volt.Desktop.ViewModels;
using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>
/// Starts of which it is known what made them slow. The numbers are what a real Windows 11 (evaluation edition, virtual machine with three
/// threads) wrote down on 1 January 2027, when tools/dev/start/start-trial.sh gave it one cause after the other. Without any cause it
/// needed 7.7 s to the desktop and 20 s after it.
/// </summary>
public class KnownStartTests
{
    private static readonly DateTime Day = new(2027, 1, 1, 21, 0, 0, DateTimeKind.Utc);
    private static Dictionary<string, string> E(params (string Name, string Value)[] data) => data.ToDictionary(d => d.Name, d => d.Value);
    private static Dictionary<string, string> Start(int main, int post, bool update = false) => E(("BootTime", $"{main + post}"), ("MainPathBootTime", $"{main}"), ("BootPostBootTime", $"{post}"), ("BootIsRebootAfterInstall", update ? "true" : "false"));
    private static Dictionary<string, string> Blame(string name, string friendly, int total, int more, string path) => E(("Name", name), ("FriendlyName", friendly), ("TotalTime", $"{total}"), ("DegradationTime", $"{more}"), ("Path", path));

    private static (List<BootRecord> Boots, List<BootDegrader> Degraders) Read(params (int Id, DateTime Time, Dictionary<string, string> Data)[] events)
    {
        var boots = new List<BootRecord>();
        var raw = new List<(int, string, double, DateTime, string)>();
        foreach (var (id, time, data) in events) BootPerformance.Take(id, time, data, boots, raw);
        return BootPerformance.Recent(boots, raw);
    }

    private static (StartVerdict Verdict, List<BootDegrader> Blamed) Of((List<BootRecord> Boots, List<BootDegrader> Degraders) log, params (string Name, string Command, double Cpu)[] list)
    {
        var rows = list.Select(l => (l, Slow: log.Degraders.Where(d => d.BelongsTo(l.Name, l.Command)).ToList()))
            .Select(x => new StartProgram(x.l.Name, x.l.Cpu, x.Slow.Select(d => d.WorstSeconds).DefaultIfEmpty(0).Max(), x.Slow.Select(d => d.Boots).DefaultIfEmpty(0).Max())).ToList();
        return (StartCause.Of(log.Boots[0].MainPathSeconds, log.Boots[0].PostBootSeconds, rows, OptimizationViewModel.Outside(log.Degraders, [.. list.Select(l => (l.Name, l.Command))])), log.Degraders);
    }

    private static readonly (string, string, double) OneDrive = ("OneDrive", @"C:\Users\x\AppData\Local\Microsoft\OneDrive\OneDrive.exe /background", 0.6);

    [Fact]
    public void One_heavy_program_is_named_with_a_time_that_is_possible()
    {
        var (v, blamed) = Of(Read((101, Day, Blame("heavy.exe", " ", 59416, 54416, @"C:\trial\heavy.exe")), (100, Day, Start(7888, 48800)), (101, Day.AddMinutes(-3), Blame("heavy.exe", " ", 59472, 54472, @"C:\trial\heavy.exe")),
            (110, Day.AddMinutes(-3), Blame("SMSSInit", "", 21690, 11690, "")), (100, Day.AddMinutes(-3), Start(28457, 48600))), ("Heavy", @"C:\trial\heavy.exe cpu 30 2", 59.4), OneDrive);
        Assert.Equal(("programs", "Heavy"), (v.Key, v.Names[0]));
        var only = Assert.Single(blamed); // the start of Windows itself is nobody who could be turned off
        Assert.Equal("heavy.exe", only.Name); // Windows had a space for it
        // Without it the start was 28 s shorter; Volt said 54.
        Assert.InRange(only.WorstSeconds, 22, 34);
    }

    [Fact]
    public void Twelve_small_ones_are_found_although_Windows_blames_nobody()
    {
        var list = Enumerable.Range(1, 12).Select(i => ($"Small{i}", $@"C:\trial\small{i}.exe cpu 3", 3.1)).Append(OneDrive).ToArray();
        var log = Read((100, Day, Start(7608, 62700)), (100, Day.AddMinutes(-3), Start(7796, 62300)));
        Assert.Empty(log.Degraders);
        var v = Of(log, list).Verdict;
        Assert.Equal(("many", 12), (v.Key, v.Count));
        Assert.InRange(v.Seconds, 34, 52); // measured: 43 s longer
        string said = OptimizationViewModel.BootSentence(v);
        Assert.Contains("Small1, Small2, Small3", said);
        Assert.Contains("12", said);
    }

    [Fact]
    public void A_slow_drive_is_not_the_fault_of_Explorer()
    {
        // 110 requests and 90 MB a second, like a hard disk.
        var log = Read((101, Day, Blame("explorer.exe", "Windows Explorer", 20425, 15425, @"C:\Windows\explorer.exe")), (100, Day, Start(72807, 120359)));
        Assert.Equal("drive", Of(log, OneDrive).Verdict.Key);
        // A program that only waited for the drive as well is mentioned, but not as the cause.
        var both = Of(Read((101, Day, Blame("heavy.exe", " ", 59472, 54472, @"C:\trial\heavy.exe")), (100, Day, Start(72807, 120359))), ("Heavy", @"C:\trial\heavy.exe", 59.4)).Verdict;
        Assert.Equal(("drive", "Heavy"), (both.Key, both.Names[0]));
        Assert.Contains("Heavy", OptimizationViewModel.BootSentence(both));
        var items = new List<HealthItem>();
        HealthCheck.Boot(items, log);
        Assert.DoesNotContain("Explorer", items[0].Args[2]);
    }

    [Fact]
    public void A_program_that_reads_a_lot_is_named()
    {
        var (v, blamed) = Of(Read((101, Day, Blame("reader.exe", " ", 17942, 12942, @"C:\trial\reader.exe")), (100, Day, Start(7744, 37500))), ("Reader", @"C:\trial\reader.exe disk 3000", 0.9));
        Assert.Equal(("programs", "Reader"), (v.Key, v.Names[0]));
        Assert.InRange(blamed[0].WorstSeconds, 10, 20); // measured: 19 s
    }

    [Fact]
    public void Who_costs_nothing_is_not_blamed()
    {
        Assert.Equal("fine", Of(Read((100, Day, Start(7509, 20800))), ("Sleeper", @"C:\trial\sleeper.exe sleep 60", 0.1), OneDrive).Verdict.Key); // runs for a minute and only waits
        Assert.Equal("fine", Of(Read((100, Day, Start(7434, 19600))), OneDrive).Verdict.Key); // a service that needed 40 s to start, beside everything else
        // The antivirus of Windows stands in every second start with two seconds.
        var log = Read((101, Day, Blame("MsMpEng.exe", "Antimalware Service Executable", 7042, 2042, @"C:\ProgramData\Microsoft\Windows Defender\Platform\4\MsMpEng.exe")), (100, Day, Start(7614, 20000)),
            (101, Day.AddMinutes(-3), Blame("MsMpEng.exe", "Antimalware Service Executable", 6967, 1967, @"C:\ProgramData\Microsoft\Windows Defender\Platform\4\MsMpEng.exe")), (100, Day.AddMinutes(-3), Start(7393, 20400)));
        Assert.Equal("fine", Of(log, OneDrive).Verdict.Key);
    }

    /// <summary>Made up: these two cannot be had from a virtual machine.</summary>
    [Fact]
    public void Old_blame_and_the_end_of_an_update_do_not_count()
    {
        var log = Read([(101, Day.AddDays(-50), Blame("gone.exe", "Removed long ago", 90000, 80000, @"C:\gone.exe")), (100, Day.AddDays(-50), Start(9000, 110000)),
            (101, Day, Blame("TiWorker.exe", "Windows Modules Installer Worker", 90000, 80000, @"C:\Windows\WinSxS\TiWorker.exe")), (100, Day, Start(60000, 100000, update: true)),
            .. Enumerable.Range(1, 5).Select(i => (100, Day.AddDays(-i), Start(8000, 20000)))]);
        Assert.Empty(log.Degraders);
        Assert.Equal(8, log.Boots[0].MainPathSeconds);
        Assert.Equal("fine", Of(log, OneDrive).Verdict.Key);
        // A PC with nothing else still gets an answer.
        Assert.Single(Read((100, Day, Start(60000, 100000, update: true))).Boots);
    }

    [Fact]
    public void Who_holds_up_the_shutdown_has_a_name()
    {
        var times = new List<(DateTime, double)>();
        var blamed = new List<(string, double, DateTime, string)>();
        ShutdownPerformance.Take(203, Day, Blame("VoltWait", "", 34971, 30971, ""), times, blamed);
        ShutdownPerformance.Take(201, Day, Blame("tool.exe", " ", 9000, 8000, ""), times, blamed);
        ShutdownPerformance.Take(200, Day, E(("ShutdownTime", "42000")), times, blamed);
        Assert.Equal(["VoltWait", "tool.exe"], ShutdownPerformance.Summarize(times, blamed).Culprits);
    }

    /// <summary>Made up. A driver holds up the way to the desktop, so the time after it says nothing about what it cost.</summary>
    [Fact]
    public void A_slow_driver_keeps_its_time()
    {
        var (v, blamed) = Of(Read((102, Day, Blame("bad.sys", "Bad Driver", 42000, 40000, @"C:\Windows\System32\drivers\bad.sys")), (100, Day, Start(48000, 20000))), OneDrive);
        Assert.Equal(40, blamed[0].WorstSeconds);
        Assert.Equal(("others", "Bad Driver"), (v.Key, v.Names[0]));
    }

    [Fact]
    public void Every_answer_has_words()
    {
        foreach (string key in new[] { "programs", "many", "others", "drive", "fine" })
        {
            string said = OptimizationViewModel.BootSentence(new(key, ["Example"], 5, 20));
            Assert.DoesNotContain("boot.", said);
            Assert.DoesNotContain("{", said);
        }
        Assert.Equal(Loc.T("boot.drive"), OptimizationViewModel.BootSentence(new("drive", [])));
    }
}
