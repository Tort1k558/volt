using Volt.Core.Analysis;
using Volt.Desktop.Infrastructure;

namespace Volt.Desktop.ViewModels;

/// <summary>
/// Every answer "What happened?" can give, for a made-up PC: the tests go through them, and "--snapshot-answers" draws each. Most are
/// rare, and nobody would see that one is cut or has lost its step.
/// </summary>
internal static class AnswerExamples
{
    private static NetworkPath Way(double ms, int late) => NetworkPath.Of([.. Enumerable.Repeat(ms, 80 - late), .. Enumerable.Repeat(ms + 260, late)], 80);
    private static NetworkPath Silent => NetworkPath.Of([], 80);

    public static IEnumerable<(string Name, Action<TroubleViewModel> Show)> All()
    {
        // ---- slow
        const long GB = 1L << 30;
        BusyProgram P(string name, double cpu, double cores = 0.4, long memory = GB, double moved = 0) => new(name, cpu, cores, memory, 0) { Moved = moved };
        string path = Loc.F("trouble.slow.path", @"C:\Program Files\Example Software\Updates\example-updater.exe");
        SlowState calm = new(12, 1, 4, "C:", 9 * GB, 32 * GB, 4.2, 3.6, [P("example.exe", 6), P("browser.exe", 3), P("chat.exe", 2)]);
        (string, Action<TroubleViewModel>) Slow(string name, SlowState s, SlowVerdict v, string about = "") => ("slow-" + name, t => t.ShowSlow(s, v, about));
        var busy = calm with { DiskBusy = 99 };
        yield return Slow("stuck", calm with { GHz = 0.8, RatedGHz = 3.6 }, new("stuck"));
        yield return Slow("memory", calm with { FreeMemory = GB / 2 }, new("memory", P("browser.exe", 9, memory: 14 * GB)));
        yield return Slow("paging", busy with { FreeMemory = 3 * GB }, new("paging", P("browser.exe", 9, memory: 21 * GB)));
        yield return Slow("hoard", calm with { FreeMemory = GB / 2 }, new("hoard"));
        yield return Slow("dying", busy, new("dying"));
        yield return Slow("dyingAlike", busy, new("dyingAlike"));
        yield return Slow("disk", busy, new("disk"));
        yield return Slow("disk-by", busy, new("disk", P("example-backup.exe", 4, moved: 84 << 20)), path);
        yield return Slow("disk-by-windows", busy, new("disk", P("MsMpEng.exe", 4, moved: 84 << 20)));
        yield return Slow("disk-traced", busy with { DriveUsers = [new("example-backup", 0.91, @"C:\Users\Public\Documents\Example Backup", 1)] }, new("disk", P("example-backup.exe", 4)), path);
        yield return Slow("disk-traced-windows", busy with { DriveUsers = [new("TiWorker", 0.91, @"C:\Windows\WinSxS", 1)] }, new("disk", P("TiWorker.exe", 4)));
        yield return Slow("disk-shared", busy with { DriveUsers = [new("TiWorker", 0.38, "", 1), new("browser", 0.31, "", 1), new("System", 0.12, "", 1)] }, new("disk"));
        yield return Slow("drivers", calm with { Drivers = 23 }, new("drivers"));
        yield return Slow("cpu", calm with { Cpu = 88 }, new("cpu", P("example-renderer.exe", 74, 11)), path);
        yield return Slow("cpu-service", calm with { Cpu = 88 }, new("cpu", P("svchost.exe", 74, 11)), Loc.F("trouble.slow.service", "Windows Update, Background Intelligent Transfer Service"));
        foreach (string known in new[] { "MsMpEng", "CompatTelRunner", "TiWorker", "SearchIndexer", "WmiPrvSE", "System", "MoUsoCoreWorker", "TrustedInstaller", "DismHost", "MRT", "mscorsvw", "vmmemWSL" })
            yield return Slow("cpu-" + known, calm with { Cpu = 88 }, new("cpu", P(known == "System" ? known : known + ".exe", 74, 11)));
        yield return Slow("many", calm with { Cpu = 91, Programs = [P("example-game.exe", 31), P("browser.exe", 24), P("video-converter.exe", 20)] }, new("many"));
        yield return Slow("short", calm with { Cpu = 97, Short = 81 }, new("short", P("example-builder.exe", 70)));
        yield return Slow("short-unknown", calm with { Cpu = 97, Short = 81 }, new("short"));
        yield return Slow("thread", calm, new("thread", P("example.exe", 6, 1)), path);
        yield return Slow("plan", calm with { PlanPercent = 50 }, new("plan"));
        yield return Slow("full", calm with { ShortOfSpace = 3 * GB }, new("full"));
        yield return Slow("fine", calm, new("fine"));
        yield return ("slow-looking", t => t.ShowLooking());
        yield return ("slow-failed", t => t.ShowFailure("trouble.slow.failed", "The performance counters of Windows did not answer.", () => Task.CompletedTask));

        // ---- internet
        NetworkState line = new(true, false, Way(1.2, 0), Way(21, 0), "", double.NaN, 25, 0.2, 0.1, "");
        // Without a connection nobody answers, and the figures must not say otherwise.
        NetworkState cut = line with { Connected = false, Router = Silent, Outside = Silent, NameMs = double.NaN };
        (string, Action<TroubleViewModel>) Net(string name, NetworkState s) => ("net-" + name, t => t.ShowNetwork(s));
        yield return Net("offline", cut);
        yield return Net("noAddress", cut with { NoAddress = true });
        yield return Net("addressSet", cut with { NoAddress = true, ByHand = true });
        yield return Net("cardOff", cut with { CardOff = "Example Gigabit Ethernet Controller" });
        yield return Net("portal", line with { Portal = true });
        yield return Net("clock", line with { ClockOff = TimeSpan.FromDays(-3652) });
        yield return Net("clock-ahead", line with { ClockOff = TimeSpan.FromDays(31) });
        yield return Net("noInternet", line with { Outside = Silent, NameMs = double.NaN });
        yield return Net("noRouter", line with { Router = Silent, Outside = Silent, NameMs = double.NaN });
        yield return Net("unknown", line with { Router = Silent, Outside = Silent, Reaches = true, Hosts = ["www.example.com"] });
        yield return Net("dnsDead", line with { NameMs = double.NaN, NamesElsewhere = true, NameServer = "192.168.1.1" });
        yield return Net("dnsNone", line with { NameMs = double.NaN, NamesElsewhere = true });
        yield return Net("dns", line with { NameMs = double.NaN });
        yield return Net("tunnelDead", line with { Tunnel = "Example VPN", NameMs = double.NaN });
        yield return Net("tunnel", line with { Tunnel = "Example VPN", ThroughTunnel = 134 });
        yield return Net("proxyHere", line with { DeadProxy = "127.0.0.1:8080", ProxyHere = true });
        yield return Net("proxyAway", line with { DeadProxy = "proxy.example.com:3128" });
        yield return Net("busy", line with { Outside = Way(190, 14), DownMbit = 93, UpMbit = 2 });
        yield return Net("busy-by", line with { Outside = Way(190, 14), DownMbit = 93, UpMbit = 2, Program = "example-launcher" });
        yield return Net("maybeBusy", line with { Outside = Way(24, 14), UpMbit = 2.6 });
        yield return Net("maybeBusy-by", line with { Outside = Way(24, 14), UpMbit = 2.6, Program = "cloud-backup" });
        yield return Net("homeWifi", line with { Wireless = true, Router = Way(4, 14), Outside = Way(28, 14) });
        yield return Net("homeCable", line with { Router = Way(4, 14), Outside = Way(28, 14) });
        yield return Net("provider", line with { Outside = Way(28, 14) });
        yield return Net("somewhere", line with { Router = Silent, Outside = Way(28, 14) });
        yield return Net("ipv6", line with { DeadSix = true });
        yield return Net("slowCable", line with { LinkMbit = 100, CardMbit = 1000 });
        yield return Net("slowSet", line with { LinkMbit = 100, CardMbit = 1000, LinkFixed = true });
        yield return Net("far", line with { Outside = Way(620, 0) });
        yield return Net("fine", line);
        yield return Net("fine-notes", line with { Hosts = ["www.example.com", "store.example.net", "a.example", "b.example"], Blocked = ["example-launcher"] });
        yield return Net("tunnelBlocks", new(true, false, NetworkPath.Of([], 5), NetworkPath.Of([], 5), "WireGuard", double.NaN, double.NaN, 0, 0, ""));
        yield return Net("namesOnly", new(true, false, NetworkPath.Of(Enumerable.Repeat(1d, 80), 80), NetworkPath.Of([], 5), "", double.NaN, 30, 0, 0, "") { Page = false });
        yield return ("net-measuring", t => t.ShowMeasuring());

        // ---- heat
        HeatReport warm = new(81, 64, 9, 1, 30) { CpuLimit = 95 };
        (string, Action<TroubleViewModel>) Heat(string name, HeatReport h) => ("heat-" + name, t => t.ShowHeat(h));
        (string, Action<TroubleViewModel>) Who(string name, HeatReport h, HeatCause cause, string about = "") => ("heat-" + name, t => t.ShowHeat(h, new(55, calm.Programs, [], [], 5), cause, about));
        yield return Who("program", warm, new("program", P("example-updater.exe", 63, 10)), path);
        yield return Who("program-windows", warm, new("program", P("MsMpEng.exe", 41, 6)));
        yield return Who("program-service", warm, new("program", P("svchost.exe", 41, 6)), Loc.F("trouble.slow.service", "Windows Update"));
        yield return Who("program-system", warm, new("program", P("System", 41, 6)));
        yield return Who("core", warm, new("core", P("example-updater.exe", 6.3, 1)), path);
        yield return Who("card", warm with { Gpu = 88 }, new("card", Card: new("example-miner", 97, 4000)));
        yield return Who("many", warm, new("many"));
        yield return Who("fan", warm with { Cpu = 96 }, new("fan", Fan: "CPU Fan"));
        yield return Who("plan", warm with { Cpu = 58 }, new("plan"));
        yield return Heat("restHot", warm with { CpuAtRest = 74 });
        yield return Heat("hot", warm with { Gpu = 104 });
        yield return Heat("limit", warm with { Cpu = 95, CpuLoad = 98 });
        yield return Heat("warm", warm with { Cpu = 84 });
        yield return Heat("idle", warm with { Cpu = 52, Gpu = 44 });
        yield return Heat("fine", warm with { Cpu = 72, Gpu = 78, CpuLoad = 60, GpuLoad = 97 });
        yield return Heat("fine-noGpu", warm with { Cpu = 72, CpuLoad = 88 });
        yield return Heat("partly-cpu", warm with { Cpu = double.NaN, GpuLoad = 97, CpuLimit = double.NaN });
        yield return Heat("partly-gpu", warm with { Cpu = 70, Gpu = double.NaN, CpuLoad = 90 });
        yield return Heat("none", new(double.NaN, double.NaN, 20, 10, 0));
        yield return Who("card-windows", new HeatReport(60, 70, 10, 40, 30), new HeatCause("card", Card: new GpuUser("dwm", 38, 400)));
        yield return ("heat-looking", t => t.ShowHeatLooking());

        // ---- sound and microphone
        foreach (string key in new[] { "service", "none", "muted", "elsewhere", "programMuted", "virtual", "arrives", "silent", "broken", "handsfree", "off", "unplugged", "exclusive", "monitor" })
            yield return ("sound-" + key, t => t.ShowSound(new(key, "example-chat", key == "elsewhere" ? "Example 27Q (HDMI)" : "Speakers (Example High Definition Audio)", "Headphones (Example Wireless 700)") { SwitchedOff = key is "arrives" or "silent" ? "Line Out (Example Audio)" : "" }));
        yield return ("sound-exclusiveSomeone", t => t.ShowSound(new("exclusive", Default: "Speakers (Example Audio)")));
        yield return ("sound-listening", t => t.ShowListening());
        yield return ("sound-failed", t => t.ShowFailure("trouble.nosound.failed", "Element not found.", () => Task.CompletedTask));
        foreach (string key in new[] { "service", "none", "off", "muted", "busy", "failed", "elsewhere", "split", "hears", "other", "zero", "quiet" })
            yield return ("mic-" + key, t => t.ShowMicrophone(new(key, "Headset Microphone (Example Wireless 700)", "Webcam Microphone (Example Cam)", "example-chat", Volume: 0.35)));
        foreach (string closed in new[] { "device", "apps", "desktop", "any" })
            yield return ("mic-closed-" + closed, t => t.ShowMicrophone(new("closed", Closed: closed)));

        // ---- sleep
        var at = DateTime.UtcNow;
        SleepState sleeps = new() { AfterMinutes = 15, KeptBy = [], LastWakeUtc = at.AddHours(-2) };
        (string, Action<TroubleViewModel>) Sleep(string name, SleepState s) => ("sleep-" + name, t => t.ShowSleep(s));
        SleepState Woken(string kind, string by) => sleeps with { WakerKind = kind, WakerName = by, WakerTimes = 5, WakerLastUtc = at.AddHours(-9), LastWakeBy = by };
        yield return Sleep("driver", sleeps with { CanSleep = false, NoGraphicsDriver = true });
        yield return Sleep("unable", sleeps with { CanSleep = false });
        yield return Sleep("hibernate", sleeps with { CanSleep = false, CanHibernate = true, HibernateOn = true });
        yield return Sleep("hibernateOff", sleeps with { CanSleep = false, CanHibernate = true });
        yield return Sleep("died", sleeps with { Died = 4 });
        yield return Sleep("blind", sleeps with { Blind = 3 });
        yield return Sleep("drain", sleeps with { LossPerHour = 4.1 });
        yield return Sleep("wake-timer", Woken("timer", @"Microsoft\Windows\UpdateOrchestrator\Reboot"));
        yield return Sleep("wake-network", Woken("network", "Example Gigabit Ethernet Controller"));
        yield return Sleep("wake-device", Woken("device", "USB Root Hub (USB 3.0)"));
        yield return Sleep("never", sleeps with { AfterMinutes = 0 });
        yield return Sleep("kept", sleeps with { KeptBy = ["browser.exe", "Example High Definition Audio"] });
        yield return Sleep("several", Woken("timer", @"Microsoft\Windows\UpdateOrchestrator\Reboot") with { LossPerHour = 4.1, AfterMinutes = 0, KeptBy = null });
        yield return Sleep("fine", sleeps);
        yield return Sleep("fine-unseen", sleeps with { KeptBy = null });
        yield return ("sleep-failed", t => t.ShowFailure("trouble.sleep.failed", "Access is denied.", () => Task.CompletedTask));

        // ---- games
        yield return ("game-none", t => t.ShowNoGame(auto: true));
        yield return ("game-rights", t => t.ShowNoGame(auto: true, frames: false));
        yield return ("game-off", t => t.ShowNoGame(auto: false));
        yield return ("game-card", t => t.ShowWrongCard(1, "Example Racing 2027", "Example Graphics 770", "Example GeForce RTX 5070"));
        yield return ("game-found", t => t.ShowGame(1, "Example Racing 2027", at.AddHours(-3), 118, 27));
    }
}
