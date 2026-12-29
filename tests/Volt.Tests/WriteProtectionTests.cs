using System.IO;
using Volt.Desktop.Infrastructure;
using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>"Why is my USB flash drive now read-only?" (superuser.com/questions/543067, 818973, 483719, 1125282).</summary>
[Collection("virtual drives")] // one after the other: they see each other's drives come and go
public class WriteProtectionTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    public void Every_kind_has_its_own_words_and_one_stick_is_told_once()
    {
        Assert.Equal(["volume", "disk", "policy", "device", "disk"], new[] { WriteProtection.Judge(true, false, true), WriteProtection.Judge(false, true, false), WriteProtection.Judge(false, false, true), WriteProtection.Judge(false, false, false), WriteProtection.Judge(false, true, true) });
        var items = new List<HealthItem>();
        HealthCheck.Protected(items, [new("E:", 3, "device"), new("F:", 3, "device"), new("G:", 4, "volume"), new("H:", 4, "volume")]);
        Assert.Equal(["readonly.device", "readonly.volume", "readonly.volume"], items.Select(i => i.Key));
        Assert.Equal(["E:, F:", "3"], items[0].Args);
        Assert.Equal(["G:", "G"], items[1].Args);
        items.Clear();
        HealthCheck.Protected(items, [new("E:", 3, "none")]);
        Assert.Equal(("readonly.none", HealthLevel.Ok), Assert.Single(items) is var fine ? (fine.Key, fine.Level) : default);
        Assert.NotEqual("health.readonly.none.title", Loc.F("health.readonly.none.title", "E:"));
        // "E:: not write-protected": the letter brings its colon along.
        foreach (string kind in new[] { "device", "disk", "volume", "policy", "none" }) Assert.DoesNotContain("::", Loc.F($"health.readonly.{kind}.title", "E:", "3"));
        foreach (string kind in new[] { "device", "disk", "volume", "policy" })
            foreach (string part in new[] { "title", "detail", "advice" }) Assert.NotEqual($"health.readonly.{kind}.{part}", Loc.F($"health.readonly.{kind}.{part}", "E:", "3"));
        Assert.Contains("select disk 3", Loc.F("health.readonly.disk.advice", "E:", "3"));
    }

    /// <summary>With virtual drives, on the servers of GitHub only.</summary>
    [Fact]
    public void Each_kind_is_recognised_on_a_real_drive()
    {
        _ = WriteProtection.Read();
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
        string file = Path.Combine(Path.GetTempPath(), $"volt-ro-{Guid.NewGuid():N}.vhdx"), letter = "QRSTUV".First(c => !Directory.Exists($"{c}:\\")) + ":", script = file + ".txt";
        void Part(params string[] lines)
        {
            File.WriteAllLines(script, lines);
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("diskpart.exe", $"/s \"{script}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
            string said = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            if (p.ExitCode != 0) output.WriteLine(said);
            Thread.Sleep(1500);
        }
        string Kind() => string.Join(",", WriteProtection.Read(alsoVirtual: true).Where(d => d.Letter == letter).Select(d => d.Kind));
        string select = $"select vdisk file=\"{file}\"", volume = "select volume " + letter[..1];
        try
        {
            Part($"create vdisk file=\"{file}\" maximum=300 type=expandable", select, "attach vdisk", "create partition primary", "format fs=fat32 quick", "assign letter=" + letter[..1]);
            Assert.True(Directory.Exists(letter + "\\"));
            Assert.Equal("", Kind());
            Part(select, "attributes disk set readonly");
            Assert.Equal("disk", Kind());
            Assert.DoesNotContain(WriteProtection.Read(), d => d.Letter == letter); // a virtual drive is nobody's trouble
            Part(select, "attributes disk clear readonly", volume, "attributes volume set readonly");
            Assert.Equal("volume", Kind());
            Part(volume, "attributes volume clear readonly", select, "detach vdisk");
            Part(select, "attach vdisk readonly");
            Assert.Equal("device", Kind());
        }
        finally { Part(select, "detach vdisk"); File.Delete(file); File.Delete(script); }
    }
}
