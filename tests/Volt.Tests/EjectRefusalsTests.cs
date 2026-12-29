using Volt.Desktop.Infrastructure;
using Volt.Desktop.ViewModels;
using Volt.Windows.Inventory;
using Volt.Windows.Space;

namespace Volt.Tests;

/// <summary>"How do you disconnect a USB drive when getting a 'this device is currently in use'?" (superuser.com/questions/387286, 1660565).</summary>
public class EjectRefusalsTests
{
    private static readonly DateTime Now = new(2026, 12, 29, 10, 0, 0, DateTimeKind.Utc);
    private static EjectRefusals.Note N(int secondsAgo, int pid, string program, string device = @"USBSTOR\Disk&Ven_X\1") => new(Now.AddSeconds(-secondsAgo), pid, program, device);

    /// <summary>As Windows 11 25H2 noted it on a server of GitHub, December 2026.</summary>
    [Fact]
    public void A_real_note_is_understood()
    {
        const string ns = "xmlns='http://schemas.microsoft.com/win/2004/08/events/event'";
        var note = EjectRefusals.Understand(Now, BootPerformance.Data($@"<Event {ns}><EventData><Data Name='ProcessId'>5996</Data><Data Name='ProcessNameLength'>78</Data><Data Name='ProcessName'>\Device\HarddiskVolume4\Windows\System32\WindowsPowerShell\v1.0\powershell.exe</Data><Data Name='DeviceInstanceLength'>56</Data><Data Name='DeviceInstance'>SCSI\Disk&amp;Ven_Msft&amp;Prod_Virtual_Disk\2&amp;1f4adffe&amp;0&amp;000001</Data></EventData></Event>"));
        Assert.Equal((5996, "powershell.exe"), (note!.Pid, note.Program));
        Assert.True(EjectRefusals.IsStorage(note.Device));
        Assert.Null(EjectRefusals.Understand(Now, []));
    }

    [Fact]
    public void Only_the_last_attempt_with_a_drive_counts()
    {
        var r = EjectRefusals.Judge([N(5000, 1, "old.exe"), N(12, 2, "word.exe"), N(10, 3, "photos.exe"), N(11, 2, "WORD.EXE"), N(1, 9, "game.exe", @"HID\VID_054C\1")], d => d.StartsWith("USBSTOR"), n => n.Pid == 2)!;
        Assert.Equal(["photos.exe", "WORD.EXE"], r.Programs);
        Assert.Equal(["WORD.EXE"], r.Running);
        Assert.Null(EjectRefusals.Judge([N(1, 9, "game.exe", @"HID\x")], EjectRefusals.IsStorage, _ => true));
        Assert.False(EjectRefusals.IsStorage(@"USB\VID_0000&PID_0000\not-there"));
    }

    [Fact]
    public void The_answer_names_who_is_still_in_the_way()
    {
        Assert.Equal((Loc.T("hold.eject.none"), Loc.T("hold.eject.none.text")), HoldersPanel.Tell((EjectRefusal?)null));
        string time = Now.ToLocalTime().ToString("t", Loc.Instance.Localizer.Culture);
        Assert.Equal(Loc.F("hold.eject.running", time), HoldersPanel.Tell(new(Now, ["a.exe", "b.exe"], ["b.exe"])).Text);
        Assert.DoesNotContain("a", HoldersPanel.Tell(new(Now, ["aaa.exe", "b.exe"], ["b.exe"])).Title.Split(':')[1]);
        Assert.Equal(Loc.F("hold.eject.gone", time), HoldersPanel.Tell(new(Now, ["a.exe"], [])).Text);
        Assert.Contains(Loc.T("hold.explorer"), HoldersPanel.Tell(new(Now, ["explorer.exe"], ["explorer.exe"])).Text);
        Assert.Contains(Loc.T("hold.system"), HoldersPanel.Tell(new(Now, ["System"], ["System"])).Text);
        _ = EjectRefusals.Last(TimeSpan.FromDays(1)); // the real log does no harm
    }
}
