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

    [Fact]
    public void The_drives_of_this_pc_can_be_asked() => _ = WriteProtection.Read();

    /// <summary>With virtual drives, on the servers of GitHub only.</summary>
    [Fact]
    [Trait(VirtualDrive.Trait, VirtualDrive.Drives)]
    public void Each_kind_is_recognised_on_a_real_drive()
    {
        if (!VirtualDrive.Here) return;
        using var drive = new VirtualDrive("QRSTUV", "vhdx", output.WriteLine);
        string Kind() => string.Join(",", WriteProtection.Read(alsoVirtual: true).Where(d => d.Letter == drive.Letter).Select(d => d.Kind));
        // Windows needs a moment to pass it on; what it ends at has to be right.
        void Becomes(string kind)
        {
            for (int i = 0; i < 100 && Kind() != kind; i++) Thread.Sleep(100);
            Assert.Equal(kind, Kind());
        }
        drive.Create(300, "expandable", "fat32");
        Becomes("");
        drive.Part(drive.Select, "attributes disk set readonly");
        Becomes("disk");
        Assert.DoesNotContain(WriteProtection.Read(), d => d.Letter == drive.Letter); // a virtual drive is nobody's trouble
        drive.Part(drive.Select, "attributes disk clear readonly", drive.Volume, "attributes volume set readonly");
        Becomes("volume");
        drive.Part(drive.Volume, "attributes volume clear readonly");
        Becomes("");
        drive.Detach();
        drive.Part(drive.Select, "attach vdisk readonly");
        Becomes("device");
    }
}
