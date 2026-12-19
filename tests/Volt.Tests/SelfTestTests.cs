using Volt.Windows.Inventory;

namespace Volt.Tests;

public class SelfTestTests
{
    [Fact]
    public void Sata_status_byte_reports_running_progress()
    {
        var smart = new byte[512];
        smart[363] = 0xF7; // running, 70 % remaining
        var s = DriveSelfTest.ParseSataStatus(smart);
        Assert.True(s.Running);
        Assert.Equal(30, s.ProgressPercent);
    }

    [Fact]
    public void Sata_log_gives_the_newest_entry()
    {
        var smart = new byte[512];
        var log = new byte[512];
        // Entry 1: extended, passed, 100 h. Entry 2 (newest): short, read failure, 200 h.
        log[2] = 2; log[3] = 0x00; BitConverter.GetBytes((ushort)100).CopyTo(log, 4);
        log[26] = 1; log[27] = 0x70; BitConverter.GetBytes((ushort)200).CopyTo(log, 28);
        log[508] = 2;
        var s = DriveSelfTest.ParseSata(smart, log);
        Assert.Equal("failed-read", s.LastResult);
        Assert.Equal(SelfTestKind.Short, s.LastKind);
        Assert.Equal(200, s.LastPowerOnHours);
        log[508] = 0;
        Assert.Null(DriveSelfTest.ParseSata(smart, log).LastResultCode);
    }

    [Fact]
    public void Nvme_log_distinguishes_never_run_running_and_passed()
    {
        var log = new byte[564];
        Assert.Null(DriveSelfTest.ParseNvmeLog(log).LastResultCode);   // all zero: never filled
        log[0] = 1; log[1] = 42;
        var running = DriveSelfTest.ParseNvmeLog(log);
        Assert.True(running.Running);
        Assert.Equal(42, running.ProgressPercent);
        log[0] = 0; log[4] = 0x10; BitConverter.GetBytes(4365UL).CopyTo(log, 8);
        var done = DriveSelfTest.ParseNvmeLog(log);
        Assert.Equal("passed", done.LastResult);
        Assert.Equal(SelfTestKind.Short, done.LastKind);
        Assert.Equal(4365, done.LastPowerOnHours);
    }
}
