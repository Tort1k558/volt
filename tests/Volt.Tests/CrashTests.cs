using Volt.Windows.Crashes;

namespace Volt.Tests;

public class CrashTests
{
    [Fact]
    public void Bugcheck_text_from_the_event_log_is_parsed()
    {
        var c = CrashAnalyzer.ParseBugcheckText("0x0000003b (0x00000000c0000005, 0xfffff80a10372773, 0xffff980bba516ae0, 0x0000000000000000)")!;
        Assert.Equal(0x3Bu, c.BugCheck);
        Assert.Equal(0xfffff80a10372773UL, c.Parameters[1]);
        Assert.Equal("SYSTEM_SERVICE_EXCEPTION", CrashAnalyzer.Name(c.BugCheck));
        Assert.Equal("crash.hint.driver", CrashAnalyzer.HintKey(c.BugCheck));
        Assert.Null(CrashAnalyzer.ParseBugcheckText("garbage"));
    }

    /// <summary>Found with the dumps of other people (tools/dev/dumps.py): a third of them hold paths.</summary>
    [Theory]
    [InlineData(@"\SystemRoot\system32\ntoskrnl.exe", "ntoskrnl.exe", true)]
    [InlineData(@"\SystemRoot\System32\drivers\FLTMGR.SYS", "FLTMGR.SYS", true)]
    [InlineData(@"\??\C:\Program Files (x86)\Some Tool\engine\filter.sys", "filter.sys", false)]
    [InlineData("nvlddmkm.sys", "nvlddmkm.sys", false)]
    public void A_driver_is_known_by_its_name_and_not_by_its_path(string stored, string name, bool windows)
    {
        Assert.Equal(name, CrashAnalyzer.FileName(stored));
        Assert.Equal(windows, CrashAnalyzer.IsWindowsPart(CrashAnalyzer.FileName(stored)));
    }

    [Theory]
    [InlineData("ntoskrnl.exe")]
    [InlineData("xNtKrnl.exe")] // the kernel under another name, from a real dump
    public void Synthetic_minidump_resolves_the_faulting_driver(string kernel)
    {
        // Minimal PAGEDU64 triage dump: header, triage block at 0x2000, two drivers, a stack with a third-party address.
        var b = new byte[0x4000];
        System.Text.Encoding.ASCII.GetBytes("PAGEDU64").CopyTo(b, 0);
        BitConverter.GetBytes(0xD1u).CopyTo(b, 0x38);
        BitConverter.GetBytes(0xfffff80000123456UL).CopyTo(b, 0x48); // inside ntoskrnl → not blamed
        const int list = 0x2400, entry = 144, pool = list + 2 * entry, stack = 0x3000;
        BitConverter.GetBytes((uint)stack).CopyTo(b, 0x2000 + 40);
        BitConverter.GetBytes(64u).CopyTo(b, 0x2000 + 44);
        BitConverter.GetBytes((uint)list).CopyTo(b, 0x2000 + 48);
        BitConverter.GetBytes(2u).CopyTo(b, 0x2000 + 52);
        BitConverter.GetBytes((uint)pool).CopyTo(b, 0x2000 + 56);
        int name = pool;
        void Driver(int index, string n, ulong baseAddress, uint size)
        {
            int e = list + index * entry;
            BitConverter.GetBytes((uint)name).CopyTo(b, e);
            BitConverter.GetBytes(baseAddress).CopyTo(b, e + 8 + 6 * 8);
            BitConverter.GetBytes(size).CopyTo(b, e + 8 + 8 * 8);
            BitConverter.GetBytes((uint)n.Length).CopyTo(b, name);
            System.Text.Encoding.Unicode.GetBytes(n).CopyTo(b, name + 4);
            name += 4 + n.Length * 2 + 4;
        }
        Driver(0, kernel, 0xfffff80000000000, 0x1000000);
        Driver(1, "badnet.sys", 0xfffff80100000000, 0x10000);
        BitConverter.GetBytes(0xfffff80000001000UL).CopyTo(b, stack);
        BitConverter.GetBytes(0xfffff80100000500UL).CopyTo(b, stack + 8);
        var c = CrashAnalyzer.ParseDump(b, "test.dmp", DateTime.UtcNow)!;
        Assert.Equal(0xD1u, c.BugCheck);
        Assert.Equal("badnet.sys", c.ProbableDriver);
        Assert.Equal(["badnet.sys"], c.StackDrivers);
    }

    /// <summary>The thread that notices a stuck device has nothing to do with it; the request leads to the driver that holds it.</summary>
    [Theory]
    [InlineData(true, "wifi.sys")]
    [InlineData(false, null)] // the memory is not in the dump: then nobody is accused, least of all the bystander on the stack
    public void A_power_failure_names_the_driver_that_holds_the_request(bool memory, string? culprit)
    {
        var b = new byte[0x5000];
        void P(int at, ulong v) => BitConverter.GetBytes(v).CopyTo(b, at);
        void N(int at, uint v) => BitConverter.GetBytes(v).CopyTo(b, at);
        System.Text.Encoding.ASCII.GetBytes("PAGEDU64").CopyTo(b, 0);
        N(0x38, 0x9F); P(0x40, 3); P(0x48, 0xffff900000003000); P(0x58, 0xffff900000001000);
        const int list = 0x2400, entry = 144, pool = list + 2 * entry, stack = 0x3000, blocks = 0x3800;
        N(0x2000 + 40, stack); N(0x2000 + 44, 64); N(0x2000 + 48, list); N(0x2000 + 52, 2); N(0x2000 + 56, pool);
        int name = pool;
        foreach (var (i, n, at) in new[] { (0, "wifi.sys", 0xfffff80100000000), (1, "bystander.sys", 0xfffff80200000000) })
        {
            N(list + i * entry, (uint)name); P(list + i * entry + 56, at); N(list + i * entry + 72, 0x10000);
            N(name, (uint)n.Length); System.Text.Encoding.Unicode.GetBytes(n).CopyTo(b, name + 4); name += 8 + n.Length * 2;
        }
        P(stack, 0xfffff80200000500);
        if (memory)
        {
            N(0x2000 + 120, blocks); N(0x2000 + 124, 4);
            // request, its place, device, driver: each at its own address, one after the other in the file
            for (int i = 0; i < 4; i++) { P(blocks + i * 16, 0xffff900000001000 + (ulong)i * 0x1000); N(blocks + i * 16 + 8, (uint)(0x4000 + i * 0x200)); N(blocks + i * 16 + 12, 0x200); }
            P(0x4000 + 0xB8, 0xffff900000002000); P(0x4200 + 0x28, 0xffff900000003000); P(0x4400 + 0x08, 0xffff900000004000); P(0x4600 + 0x18, 0xfffff80100000000);
        }
        var c = CrashAnalyzer.ParseDump(b, "test.dmp", DateTime.UtcNow)!;
        Assert.Equal(culprit, c.ProbableDriver);
        Assert.Equal(["bystander.sys"], c.StackDrivers);
    }

    [Fact]
    public void Non_dump_files_are_rejected() => Assert.Null(CrashAnalyzer.ParseDump(new byte[0x3000], "x", DateTime.UtcNow));
}
