using System.IO;
using Volt.Desktop.Infrastructure;
using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>"Windows keeps making these random device connect and disconnect sounds" (superuser.com/questions/125377, 53740, 488186).</summary>
[Collection("virtual drives")] // one after the other: they see each other's drives come and go
public class UsbWatchTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static readonly DateTime Now = new(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc);
    private static UsbWatch.Move M(double secondsAgo, bool came, string device) => new(Now.AddSeconds(-secondsAgo), came, device);
    private static IEnumerable<UsbWatch.Move> Cycles(string device, int times, double pause) => Enumerable.Range(0, times).SelectMany(i => new[] { M(5000 - i * 200, false, device), M(5000 - i * 200 - pause, true, device) });

    [Fact]
    public void Who_goes_and_comes_back_again_and_again_is_named()
    {
        var found = UsbWatch.Judge([.. Cycles("mouse", 7, 2), .. Cycles("camera", 3, 1), .. Cycles("stick", 2, 5), .. Cycles("phone", 9, 90), M(9, true, "new")], Now, d => d.ToUpperInvariant());
        Assert.Equal([("MOUSE", 7), ("CAMERA", 3)], found.Select(f => (f.Name, f.Times)));
        Assert.Empty(UsbWatch.Judge(Cycles("mouse", 7, 2).Select(m => m with { TimeUtc = m.TimeUtc.AddDays(-2) }), Now, d => d));
    }

    [Fact]
    public void The_last_one_is_told_only_when_it_came_alone()
    {
        List<(string, DateTime)> boot = [.. Enumerable.Range(0, 9).Select(i => ($"d{i}", Now.AddMinutes(-10).AddSeconds(i / 5.0)))];
        Assert.Null(UsbWatch.Newest(boot, Now));
        Assert.Equal("stick", UsbWatch.Newest([.. boot, ("stick", Now.AddMinutes(-3))], Now)?.Device);
        Assert.Null(UsbWatch.Newest([.. boot, ("stick", Now.AddMinutes(-50))], Now.AddMinutes(60)));
        Assert.Null(UsbWatch.Newest([], Now));
        Assert.Equal(@"USB\VID_046D&PID_C52B\5&1", UsbWatch.DeviceOf(@"\\?\USB#VID_046D&PID_C52B#5&1#{a5dcbf10-6530-11d2-901f-00c04fb951ed}"));
    }

    [Fact]
    public void One_answer_in_plain_words()
    {
        var items = new List<HealthItem>();
        HealthCheck.Restless(items, [new("USB Gaming Mouse", 7, Now)], Now.AddHours(-2), ("Stick", Now));
        Assert.Equal(("usb.flapping", "USB Gaming Mouse", "7"), Assert.Single(items) is var i ? (i.Key, i.Args[0], i.Args[1]) : default);
        items.Clear();
        HealthCheck.Restless(items, [], Now, ("Stick", Now));
        Assert.Equal(("usb.last", HealthLevel.Info), Assert.Single(items) is var l ? (l.Key, l.Level) : default);
        foreach (string key in new[] { "health.usb.flapping.title", "health.usb.flapping.detail", "health.usb.flapping.advice", "health.usb.last.title", "health.usb.last.detail" }) Assert.NotEqual(key, Loc.F(key, "a", "b", "c", "d"));
        _ = UsbWatch.Latest(); // the devices of this PC do no harm
    }

    /// <summary>Servers have no USB, but the same messages come for drives, and a virtual one can be pulled out. On GitHub only.</summary>
    [Fact]
    public void Windows_really_reports_coming_and_going()
    {
        using var watch = UsbWatch.Create(new("53F56307-B6BF-11D0-94F2-00A0C91EFB8B")); // drives
        Assert.NotNull(watch);
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
        string file = Path.Combine(Path.GetTempPath(), $"volt-usb-{Guid.NewGuid():N}.vhdx"), script = file + ".txt";
        void Part(params string[] lines)
        {
            File.WriteAllLines(script, lines);
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("diskpart.exe", $"/s \"{script}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
            p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            Thread.Sleep(1500);
        }
        string select = $"select vdisk file=\"{file}\"";
        try
        {
            Part($"create vdisk file=\"{file}\" maximum=100 type=expandable", select, "attach vdisk");
            for (int i = 0; i < 3; i++) { Part(select, "detach vdisk"); Part(select, "attach vdisk"); }
            foreach (var m in watch.Moves()) output.WriteLine($"USB {m.TimeUtc:HH:mm:ss.f} {(m.Came ? "came" : "went")} {m.Device}");
            // A virtual drive gets another number each time; a USB device keeps its own as long as it stays in its port.
            var moves = watch.Moves().Where(m => m.Device.Contains("Virtual", StringComparison.OrdinalIgnoreCase)).ToList();
            string name = UsbWatch.NameOf(moves[^1].Device);
            output.WriteLine($"USB called \"{name}\"");
            Assert.Contains("Virtual", name);
            Assert.Equal(3, Assert.Single(UsbWatch.Judge(moves.Select(m => m with { Device = m.Device[..m.Device.LastIndexOf('&')] }), DateTime.UtcNow, d => d)).Times);
        }
        finally { Part(select, "detach vdisk"); File.Delete(file); File.Delete(script); }
    }
}
