using System.Text;
using Volt.Desktop.ViewModels;
using Volt.Windows.Inventory;
using Volt.Windows.Optimization;

namespace Volt.Tests;

/// <summary>"How do I get Windows to measure startup impact?" (superuser.com/questions/502637). It does measure and shows one word.</summary>
public class StartupCostTests
{
    private const string Discord = @"C:\Users\x\AppData\Local\Discord\app-1.0\Discord.exe";
    /// <summary>The form Windows 11 really writes, taken from a server; the values are made up.</summary>
    private static string Xml(params (string Path, long Us, long Bytes)[] programs) => "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\n<StartupData IntervalStartMs=\"61385\" IntervalEndMs=\"151385\">\n" + string.Concat(programs.Select(p =>
        $"\t<Process Name=\"{p.Path}\" PID=\"4404\" StartedInTraceSec=\"68.448\">\n\t\t<StartTime>2026/12/30:13:50:03.7961525</StartTime>\n\t\t<CommandLine><![CDATA[\"{p.Path}\" /a]]></CommandLine>\n\t\t<DiskUsage Units=\"bytes\">{p.Bytes}</DiskUsage>\n\t\t<CpuUsage Units=\"us\">{p.Us}</CpuUsage>\n\t\t<ParentPID>7612</ParentPID>\n\t\t<ParentName>explorer.exe</ParentName>\n\t</Process>\n")) + "</StartupData>";

    private static List<StartedProgram> Parse(string xml, bool tight = false)
    {
        if (tight) xml = xml.Replace("\n", "").Replace("\t", "");
        using var s = new MemoryStream([.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(xml)]);
        return StartupCost.Parse(s);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // without line breaks two values follow each other directly
    public void The_notes_of_windows_are_read(bool tight)
    {
        var p = Parse(Xml((Discord, 2_500_000, 80 << 20), (@"C:\b.exe", 28_307, 0)), tight);
        Assert.Equal([new(Discord, 2.5, 80), new(@"C:\b.exe", 0.028307, 0)], p);
    }

    [Fact]
    public void All_processes_of_a_program_count_and_the_middle_start_decides()
    {
        List<StartedProgram> Start(double a, double b) => [new(Discord, a, 10), new(Discord, b, 20), new(@"C:\else.exe", 99, 999)];
        var cost = StartupCost.Of([Start(1, 1), Start(2, 1), Start(20, 5), [new(@"C:\else.exe", 1, 1)]], p => p == Discord);
        Assert.Equal((3.0, 30.0), cost); // the start without it does not count as zero
        Assert.Null(StartupCost.Of([Start(1, 1)], p => p == "nothing"));
        Assert.Null(StartupCost.Of([], _ => true));
    }

    [Fact]
    public void What_runs_others_is_not_counted_for_each_of_them()
    {
        const string host = @"C:\Windows\System32\rundll32.exe";
        List<List<StartedProgram>> starts = [[new(host, 5, 50), new(host, 0.1, 1), new(Discord, 2, 20)]];
        StartupItem Entry(string name) => new() { Name = name, Command = $@"{host} C:\Drivers\{name}.dll,Start" };
        Assert.Null(StartupCost.Of(starts, Entry("Tray").Starts)); // both would have been told 5.1 s
        Assert.Null(StartupCost.Of(starts, Entry("Touchpad").Starts));
        Assert.NotNull(StartupCost.Of(starts, p => p == Discord));
    }

    [Fact]
    public void Only_the_starts_of_this_user_and_of_late_are_taken_and_a_broken_file_hides_nothing()
    {
        using var dir = new TempDir();
        void Write(string name, string text, double daysAgo) { string f = Path.Combine(dir.Path, name); File.WriteAllText(f, text, Encoding.Unicode); File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddDays(-daysAgo)); }
        Write("S-1-5-21-1_StartupInfo1.xml", Xml((@"C:\old.exe", 1, 1)), 5);
        Write("S-1-5-21-1_StartupInfo2.xml", Xml((@"C:\new.exe", 1, 1)), 1);
        Write("S-1-5-21-1_StartupInfo3.xml", Xml((@"C:\cut.exe", 1, 1))[..300], 2);
        Write("S-1-5-21-1_StartupInfo4.xml", Xml((@"C:\ancient.exe", 1, 1)), 200);
        Write("S-1-5-21-11_StartupInfo1.xml", Xml((@"C:\other.exe", 1, 1)), 1);
        Assert.Equal([@"C:\new.exe", @"C:\old.exe"], StartupCost.Read(dir.Path, "S-1-5-21-1", DateTime.UtcNow).Select(s => s[0].Path));
        Assert.Empty(StartupCost.Read(dir.Path, "", DateTime.UtcNow));
        Assert.Empty(StartupCost.Read(Path.Combine(dir.Path, "missing"), "S-1", DateTime.UtcNow));
        Assert.NotNull(StartupCost.Read()); // the real folder, with or without rights
    }

    [Fact]
    public void A_process_is_given_to_the_right_entry()
    {
        var discord = new StartupItem { Name = "Discord", Command = "\"C:\\Users\\x\\AppData\\Local\\Discord\\Update.exe\" --processStart Discord.exe" };
        Assert.True(discord.Starts(Discord));
        Assert.True(discord.Starts(@"C:\Users\x\AppData\Local\Discord\Update.exe"));
        Assert.False(discord.Starts(@"C:\Users\x\AppData\Local\slack\Update.exe")); // half of all programs have a file of this name

        // An entry in the start-up folder is a shortcut; what counts is where it leads.
        var shortcut = new StartupItem { Name = "Mixer.lnk", Command = @"C:\Users\x\Startup\Mixer.lnk", Target = "\"C:\\Tools\\vm.exe\"" };
        Assert.True(shortcut.Starts(@"C:\Tools\vm.exe"));
        Assert.False(shortcut.Starts(@"C:\Users\x\Startup\other.exe"));

        var app = new StartupItem { Name = "Task", Title = "Phone Link", Command = "Microsoft.YourPhone_8wekyb3d8bbwe", Packaged = true };
        Assert.True(app.Starts(@"C:\Program Files\WindowsApps\Microsoft.YourPhone_1.24_x64__8wekyb3d8bbwe\PhoneExperienceHost.exe"));
        Assert.False(app.Starts(@"C:\Program Files\WindowsApps\Microsoft.YourPhoneOther_1.24_x64__8wekyb3d8bbwe\a.exe"));
        Assert.False(app.Starts(@"C:\x.exe"));
    }

    [Fact]
    public void The_list_shows_numbers_and_never_a_zero_for_what_is_unknown()
    {
        var item = new StartupItem { Name = "Discord", Enabled = true };
        Assert.Equal("—", new StartupRow(item, null!, [], null).Work);
        string work = new StartupRow(item, null!, [], (2.46, 83.4)).Work;
        Assert.Matches(@"2[.,]5", work);
        Assert.Contains("83", work);
        Assert.Matches(@"0[.,]1", new StartupRow(item, null!, [], (0.004, 0.2)).Work); // "less than", not nothing
    }
}
