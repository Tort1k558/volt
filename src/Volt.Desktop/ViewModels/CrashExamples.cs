using Volt.Core.Analysis;
using Volt.Windows.Crashes;
using Volt.Windows.Inventory;

namespace Volt.Desktop.ViewModels;

/// <summary>Every kind of answer the page Crashes can give, for made-up PCs: the tests go through them, and "--snapshot-crashes" draws each.</summary>
internal static class CrashExamples
{
    public static IEnumerable<(string Name, CrashCase Case)> All()
    {
        var now = DateTime.UtcNow;
        CrashInfo C(double days, uint code, string? driver = null, params ulong[] p) => new() { TimeUtc = now.AddDays(-days), BugCheck = code, Parameters = p.Length > 0 ? p : [1, 2, 3, 4], ProbableDriver = driver, StackDrivers = driver is null ? [] : [driver, "dxgkrnl.sys"], Source = driver is null ? "event" : "dump" };
        CrashInfo W(double days, string kind) { var c = C(days, 0x124); c.Hardware = new(c.TimeUtc, true, kind); return c; }
        SuddenStop S(double days, string kind, string clue = "") => new(now.AddDays(-days), kind, TimeSpan.FromMinutes(4)) { Clue = clue };
        CrashCase Blue(params CrashInfo[] all) => new() { Now = now, Crashes = all, Facts = new() { Dumps = 1 } };
        CrashCase Off(params SuddenStop[] all) => new() { Now = now, Stops = all };
        Dictionary<string, DateTime> Done(params (string Id, double Days)[] steps) => steps.ToDictionary(s => s.Id, s => now.AddDays(-s.Days));
        AppCrashGroup A(string kind, string app = "ExampleGame.exe", int count = 3, string by = "", string net = "", string needs = "", double days = 0.1) => new(app, "example.dll", count, now.AddDays(-days), kind, By: by, Net: net) { Needs = needs };
        CrashCase App(AppCrashGroup g) => new() { Now = now, Apps = [g] };

        // ---- blue screens
        yield return ("blue-memory", Blue(C(0.1, 0x1A, null, 0x41792, 1, 0x10, 0), C(4, 0x4E), C(9, 0x1A)) with { Facts = new() { Dumps = 1, Memory = [new("A2", "Example", "EX-3600", 16L << 30, 3600, 3200, "", 4), new("B2", "Example", "EX-3600", 16L << 30, 3600, 3200, "", 4)] } });
        yield return ("blue-driver-named", Blue(C(0.1, 0xD1, "rtwlane.sys"), C(3, 0xD1, "rtwlane.sys"), C(8, 0xD1, "rtwlane.sys")));
        yield return ("blue-driver-once", Blue(C(0.1, 0xD1, "rtwlane.sys")));
        yield return ("blue-driver-tools", Blue(C(0.1, 0x0A), C(3, 0x3B), C(6, 0x0A)) with { Facts = new() { Dumps = 0, ToolDrivers = ["MSI Afterburner (RTCore64)"] } });
        yield return ("blue-verifier", Blue(C(0.1, 0xC4), C(1, 0xC4)));
        yield return ("blue-gpu", Blue(C(0.1, 0x116, "nvlddmkm.sys"), C(5, 0x116, "nvlddmkm.sys")));
        yield return ("blue-cpu", Blue(W(0.1, "cache"), W(5, "core")));
        yield return ("blue-cpu-bus", Blue(W(0.1, "bus")));
        yield return ("blue-hardware-unknown", Blue(W(0.1, "")));
        yield return ("blue-pcie", Blue(W(0.1, "pcie"), W(2, "pcie")));
        yield return ("blue-storage", Blue(C(0.1, 0x7A), C(2, 0x24)) with { Facts = new() { Dumps = 1, SystemDriveErrors = new DiskFault("Example SSD", 5, now.AddDays(-1)) } });
        yield return ("blue-boot", Blue(C(0.1, 0x7B)));
        yield return ("blue-power", Blue(C(0.1, 0x9F), C(7, 0x9F)));
        yield return ("blue-usb", Blue(C(0.1, 0x144)));
        yield return ("blue-windows", Blue(C(0.1, 0xC000021A)));
        yield return ("blue-monitor", Blue(new CrashInfo { TimeUtc = now.AddDays(-0.1), BugCheck = 0x139, Parameters = [2, 0, 0, 0], StackDrivers = ["win32kfull.sys"], Source = "dump" }));
        yield return ("blue-process", Blue(C(0.1, 0xEF)));
        yield return ("blue-weak", Blue(C(0.1, 0xC5)));
        yield return ("blue-weak-admin", Blue(C(0.1, 0xC5)) with { NeedsAdmin = true, Facts = new() });
        yield return ("blue-unknown", Blue(C(0.1, 0x1234)));
        yield return ("blue-unknown-admin", Blue(C(0.1, 0x1234)) with { NeedsAdmin = true, Facts = new() });
        yield return ("blue-unknown-older", Blue(C(0.1, 0x1234), C(20, 0x116, "nvlddmkm.sys"), C(21, 0x116, "nvlddmkm.sys")));
        yield return ("blue-driver-borrowed", Blue(C(0.1, 0x133), C(100, 0xD1, "rtwlane.sys")));
        yield return ("blue-manual", Blue(C(0.1, 0xE2)));
        yield return ("blue-series", Blue(C(0.1, 0x116, "nvlddmkm.sys"), C(0.12, 0x116, "nvlddmkm.sys"), C(0.14, 0x116, "nvlddmkm.sys")) with { Series = [new(now.AddDays(-0.14), now.AddDays(-0.1), 3)] });
        yield return ("blue-everything", Blue(C(0.1, 0xD1, "rtwlane.sys"), C(3, 0x116, "nvlddmkm.sys"), C(8, 0x19), W(15, "pcie"), C(40, 0x116, "nvlddmkm.sys")) with { Stops = [S(5, "power"), S(9, "power")], Apps = [A("gpu", count: 7)], Planned = new(now.AddDays(-3), "MoUsoCoreWorker.exe", true) });

        // ---- steps that were done
        CrashCase card = Blue(C(1, 0x116, "nvlddmkm.sys"), C(5, 0x116, "nvlddmkm.sys"), C(9, 0x116, "nvlddmkm.sys"));
        yield return ("done-waiting", card with { Marks = Done(("gpu.reset", 0.5)) });
        yield return ("done-failed", card with { Marks = Done(("gpu.reset", 3)) });
        yield return ("done-helped", Blue(C(20, 0x116, "nvlddmkm.sys"), C(22, 0x116, "nvlddmkm.sys"), C(24, 0x116, "nvlddmkm.sys")) with { Marks = Done(("gpu.reset", 19)) });
        yield return ("done-everyday", card with { Marks = Done(("gpu.reset", 0.5)), RanSince = _ => null });
        yield return ("done-all", card with { Marks = Done(("gpu.reset", 8), ("gpu.driver", 6), ("gpu.test", 2)) });

        // ---- without a blue screen
        yield return ("off-many", Off(S(0.1, "power"), S(4, "restart"), S(9, "power")));
        yield return ("off-load", Off(S(0.1, "power"), S(4, "power")) with { Moments = [new LastMoments(now.AddDays(-0.1), 74, 62, 71, 84, 98, 61, 58) { PowerEnd = 298, PowerPeak = 312 }] });
        foreach (string kind in new[] { "power", "restart", "button", "transition", "wake" }) yield return ("once-" + kind, Off(S(0.1, kind)));
        yield return ("off-old-blue", Off(S(0.1, "power")) with { Crashes = [C(200, 0x1A), C(210, 0x4E)], Facts = new() { Dumps = 1 } });
        yield return ("freeze", Off(S(0.1, "button"), S(3, "button"), S(8, "button")));
        yield return ("hung", Off(S(0.1, "hung")));
        yield return ("heat", Off(S(0.1, "heat")));
        yield return ("battery", Off(S(0.1, "power", "battery"), S(3, "power", "battery")));
        yield return ("hang", new() { Now = now, Facts = new() { GraphicsHangs = [now.AddDays(-0.1), now.AddDays(-9), now.AddDays(-20)] } });
        yield return ("hang-stop", Off(S(0.1, "button", "gpu")) with { Facts = new() { GraphicsHangs = [now.AddDays(-0.1)], HangStops = 1 } });

        // ---- programs
        foreach (string kind in new[] { "gpu", "system", "app", "missing", "read", "instruction", "heap", "stack", "itself", "runtime", "net", "short", "start.files", "start.version", "start.bits", "start.refused" }) yield return ("app-" + kind.Replace('.', '-'), App(A(kind)));
        yield return ("app-stranger", App(A("stranger", by: "RivaTuner Statistics Server (MSI Afterburner)")));
        foreach (string kind in new[] { "net.other", "net.missing", "net.settings", "net.access", "net.memory" }) yield return ("app-" + kind.Replace('.', '-'), App(A(kind, net: "System.IO.FileNotFoundException")));
        yield return ("app-start-missing", App(A("start.missing", needs: "physics_x64.dll")));
        yield return ("app-start-vc", App(A("start.vc", needs: "VCRUNTIME140_1.dll")));
        yield return ("app-start-directx", App(A("start.directx", needs: "d3dx9_43.dll")));
        yield return ("app-start-net", App(A("start.net", needs: ".NET Desktop Runtime 8.0")));
        yield return ("app-unrelated", new() { Now = now, Apps = [A("app"), A("app", "ExampleTool.exe"), A("system", "ExampleChat.exe"), A("heap", "ExampleEditor.exe")], Unrelated = ["a", "b", "c", "d"] });
        foreach (string advice in new[] { "small", "grown", "programs" }) yield return ("short-" + advice, new() { Now = now, Shortage = new(4, 2, now.AddDays(-0.2), 20L << 30, 16L << 30, 48L << 30, [("ExampleGame.exe", 3, 14L << 30)], advice) });

        // ---- nothing, or nothing known
        yield return ("none", new() { Now = now });
        yield return ("drive-errors", new() { Now = now, Facts = new() { SystemDriveErrors = new DiskFault("Example SSD", 9, now.AddDays(-1)) } });
        yield return ("none-older", Blue(C(80, 0x116, "nvlddmkm.sys"), C(90, 0x116, "nvlddmkm.sys")));
        yield return ("none-shortlog", new() { Now = now, LogBegins = now.AddDays(-6) });
        yield return ("planned-update", new() { Now = now, Planned = new(now.AddHours(-3), "MoUsoCoreWorker.exe", true) });
        yield return ("planned-program", new() { Now = now, Planned = new(now.AddHours(-3), "example-setup.exe", false) });
        yield return ("unread", new() { Now = now, LogRead = false });
    }
}
