using Volt.Windows.Inventory;

namespace Volt.Tests;

public class BootPerformanceTests
{
    [Fact]
    public void Degraders_are_summed_per_program_and_boot()
    {
        var t1 = new DateTime(2026, 12, 1); var t2 = new DateTime(2026, 12, 5);
        var d = BootPerformance.Summarize([("Discord.exe", 14.1, t1, ""), ("discord.exe", 2.5, t2, ""), ("Steam", 11.2, t2, "")]);
        Assert.Equal("Discord.exe", d[0].Name);
        Assert.Equal(2, d[0].Boots);
        Assert.Equal(14.1, d[0].WorstSeconds);
    }

    [Fact]
    public void Health_item_uses_the_median_and_flags_slow_starts()
    {
        var boots = new[] { 20.0, 22, 24, 19, 21 }.Select((m, i) => new BootRecord(DateTime.UtcNow.AddDays(-i), m + 25, m, 25)).ToList();
        var items = new List<HealthItem>();
        HealthCheck.Boot(items, (boots, [new BootDegrader("Discord.exe", 4, 14.2, 28)]));
        Assert.Equal("boot.ok", items[0].Key);
        Assert.Equal("21", items[0].Args[0]);
        Assert.Contains("Discord.exe ×4", items[0].Args[2]);
        HealthCheck.Boot(items, (boots.Select(b => b with { MainPathSeconds = 45 }).ToList(), []));
        Assert.Equal("boot.slow", items[1].Key);
        HealthCheck.Boot(items, null);
        Assert.Equal("boot.needsAdmin", items[2].Key);
    }

    [Theory]
    [InlineData("Steam", "\"C:\\Program Files (x86)\\Steam\\steam.exe\" -silent", @"C:\Program Files (x86)\Steam\bin\cef\steamwebhelper.exe", true)]
    [InlineData("Discord", "\"C:\\Users\\x\\AppData\\Local\\Discord\\Update.exe\" --processStart Discord.exe", @"C:\Users\x\AppData\Local\Discord\app-1.0\Discord.exe", true)]
    [InlineData("Tool", @"C:\Windows\system32\rundll32.exe x", @"C:\Windows\system32\other.exe", false)]
    [InlineData("Steam", "\"C:\\Program Files (x86)\\Steam\\steam.exe\"", @"E:\Games\cs2.exe", false)]
    public void A_slow_program_is_matched_to_its_start_up_entry(string entry, string command, string path, bool expected) =>
        Assert.Equal(expected, new BootDegrader("", 1, 5, 5, path).BelongsTo(entry, command));

    /// <summary>Servers and "light" editions of Windows have no log of starts; Volt asked for rights it already had.</summary>
    [Fact]
    public void With_administrator_rights_nobody_is_asked_for_them()
    {
        if (Environment.IsPrivilegedProcess) Assert.NotNull(BootPerformance.Read());
    }

    /// <summary>A new PC needed 60 to 80 seconds before Windows began, and Windows itself was quick (superuser.com/questions/1912221).</summary>
    [Fact]
    public void Time_that_the_bios_takes_is_told_apart_from_windows()
    {
        Assert.Equal(17.216, BootPerformance.Firmware(17216));
        foreach (object? nothing in new object?[] { null, 0, -5, "17216", int.MaxValue }) Assert.Null(BootPerformance.Firmware(nothing));
        static List<HealthItem> Of(double? s) { var l = new List<HealthItem>(); HealthCheck.Firmware(l, s); return l; }
        Assert.Equal(("boot.firmware", "72"), Of(72.4) is [var i] ? (i.Key, i.Args[0]) : default);
        Assert.Empty(Of(17));
        Assert.Empty(Of(null));
    }

    /// <summary>Seen on a real Windows 11: 91 s, two harmless programs in the list, and Windows blamed PowerShell and an installer.</summary>
    [Fact]
    public void Who_is_not_in_the_list_is_named_as_well()
    {
        BootDegrader[] blamed = [new("Visual Studio Installer", 1, 24, 24, @"C:\VS\setup.exe"), new("Windows PowerShell 5.1", 2, 16, 20, @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe"),
            new("Steam", 3, 9, 20, @"C:\Steam\steam.exe"), new("Trifle", 1, 2, 2, @"C:\t.exe")];
        var outside = Volt.Desktop.ViewModels.OptimizationViewModel.Outside(blamed, [("Steam", "\"C:\\Steam\\steam.exe\" -silent"), ("OneDrive", @"C:\OneDrive\OneDrive.exe")]);
        Assert.Equal(["Visual Studio Installer", "Windows PowerShell 5.1"], outside);
        Assert.Contains("Visual Studio Installer, Windows PowerShell 5.1", Volt.Desktop.ViewModels.OptimizationViewModel.BootSentence(new("others", outside)));
        Assert.Equal("programs", StartCause.Of(10, 40, [new("Steam", 1, 9, 3)], outside).Key); // what can be turned off here comes first
        Assert.DoesNotContain("Installer", Volt.Desktop.ViewModels.OptimizationViewModel.BootSentence(new("fine", [])));
    }
}
