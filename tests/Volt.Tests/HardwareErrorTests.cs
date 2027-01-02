using Volt.Core.Analysis;
using Volt.Core.Localization;
using Volt.Windows.Crashes;

namespace Volt.Tests;

/// <summary>"WHEA_UNCORRECTABLE_ERROR" was always blamed on the processor. The records are from dumps in public issues, cut to what is read.</summary>
public class HardwareErrorTests
{
    private static readonly DateTime Day = new(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>Puts real sections into a record as Windows lays it out.</summary>
    private static byte[] Record(params (string Kind, string Data)[] sections)
    {
        var b = new byte[128 + sections.Length * 72 + sections.Sum(s => s.Data.Length / 2)];
        "CPER"u8.CopyTo(b);
        BitConverter.GetBytes((ushort)sections.Length).CopyTo(b, 10);
        BitConverter.GetBytes(1u).CopyTo(b, 12); // fatal
        int at = 128 + sections.Length * 72;
        for (int i = 0; i < sections.Length; i++)
        {
            var data = Convert.FromHexString(sections[i].Data);
            BitConverter.GetBytes((uint)at).CopyTo(b, 128 + i * 72);
            BitConverter.GetBytes((uint)data.Length).CopyTo(b, 132 + i * 72);
            Convert.FromHexString(sections[i].Kind).CopyTo(b, 144 + i * 72);
            data.CopyTo(b, at);
            at += data.Length;
        }
        return b;
    }

    /// <summary>github.com/IGCIT/Intel-GPU-Community-Issue-Tracker-IGCIT/issues/1659: a graphics card, and Volt said "Processor".</summary>
    private static readonly byte[] GraphicsCard = Record(("54E995D9C1BB0F43AD91B44DCB3C6F35", "DF000000000000000400000001010000060410000000000086800D460004030001000000000000000000000000000000"), ("54E995D9C1BB0F43AD91B44DCB3C6F35", "DF00000000000000060000000101000006041000000000008680F1E20004030002000002000000000000000000000000"), ("54E995D9C1BB0F43AD91B44DCB3C6F35", "DF00000000000000050000000101000006041100000000008680FFE20004030000000001000000000000000000000000"));

    [Fact]
    public void A_broken_connection_names_the_port_the_card_hangs_on()
    {
        var e = HardwareErrors.ParseRecord(GraphicsCard, Day)!;
        Assert.Equal(new HardwareError(Day, true, "pcie", new PciPlace(0x8086, 0x460D, 0, 1, 0, true)), e);
    }

    /// <summary>In the real dump a filter of drives stood on the stack and was called the probable driver.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)] // the record was not saved: the parameters still tell the kind
    public void A_dump_tells_who_reported_it_and_accuses_no_driver(bool saved)
    {
        var b = new byte[0x5000];
        void P(int at, ulong v) => BitConverter.GetBytes(v).CopyTo(b, at);
        void N(int at, uint v) => BitConverter.GetBytes(v).CopyTo(b, at);
        "PAGEDU64"u8.CopyTo(b);
        N(0x38, 0x124); P(0x40, 4); P(0x48, 0xffff900000001028);
        const int list = 0x2400, pool = list + 144, stack = 0x3000, blocks = 0x3800;
        N(0x2000 + 40, stack); N(0x2000 + 44, 64); N(0x2000 + 48, list); N(0x2000 + 52, 1); N(0x2000 + 56, pool);
        N(list, pool); P(list + 56, 0xfffff80100000000); N(list + 72, 0x10000);
        N(pool, 10); System.Text.Encoding.Unicode.GetBytes("filter.sys").CopyTo(b, pool + 4);
        P(stack, 0xfffff80100000500);
        if (saved)
        {
            N(0x2000 + 120, blocks); N(0x2000 + 124, 1);
            P(blocks, 0xffff900000001000); N(blocks + 8, 0x4000); N(blocks + 12, 0x800);
            GraphicsCard.CopyTo(b, 0x4028);
        }
        var c = CrashAnalyzer.ParseDump(b, "test.dmp", Day)!;
        Assert.Equal(["filter.sys"], c.StackDrivers);
        Assert.Null(c.ProbableDriver);
        Assert.Equal("pcie", c.Hardware!.Kind);
        Assert.Equal(saved, c.Hardware.Place is not null);
    }

    [Theory]
    [InlineData("011D1E8AF94257459C33565E5CC3F7E8", "020000000100000046969E796371DB0104000000050000000000000000000000000000000700000036118000000000BE", "cache")] // SteamTools 3604, Intel
    [InlineData("011D1E8AF94257459C33565E5CC3F7E8", "0400000002000000142B28A62A0CDC01000000000000000000000000000000000000000005000000500104000000A0BA", "cache")] // MaaAssistantArknights 13672, AMD
    [InlineData("011D1E8AF94257459C33565E5CC3F7E8", "02000000020000001247E14625B6DA010A00000000000000000000000000000000000000000000004501120000102098", "cache")] // MaaAssistantArknights 9277, AMD
    public void Errors_of_the_processor_tell_where_it_happened(string section, string data, string kind) =>
        Assert.Equal(kind, HardwareErrors.ParseRecord(Record((section, data)), Day)!.Kind);

    [Theory]
    [InlineData(0xBE00000000801136UL, "cache")]
    [InlineData(0xBAA0000000040150UL, "cache")]
    [InlineData(0xF600610000015311UL, "cpu")] // superuser.com/questions/581490, "Unknown Error"
    [InlineData(0xBE00000000000400UL, "core")]
    [InlineData(0xBE00000000010091UL, "memory")]
    [InlineData(0xBEA0000000000E0BUL, "bus")]
    [InlineData(0UL, "cpu")]
    public void The_status_of_a_bank_tells_the_kind(ulong status, string kind)
    {
        Assert.Equal(kind, HardwareErrors.KindOf(status));
        // The same from the parameters of the blue screen, without a dump.
        Assert.Equal(kind, HardwareErrors.FromStop(new() { BugCheck = 0x124, Parameters = [0, 1, status >> 32, status & 0xFFFFFFFF] })!.Kind);
    }

    /// <summary>12 427 of these in five days on one PC (github.com/popcre/ai-devops/issues/4112), a Wi-Fi card.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Events_name_the_device(int version)
    {
        var values = new List<object?> { 4u, Guid.Empty, "", 0xDFUL, 0u, 0x101u, 0u, 0u, 3u, 0u, 0u, 0u, 0u };
        if (version == 1) values.Add(0u);
        values.AddRange([0u, 0x10ECu, 0xC822u, 0x28000u]);
        Assert.Equal(new HardwareError(Day, false, "pcie", new PciPlace(0x10EC, 0xC822, 3, 0, 0, false)), HardwareErrors.FromEvent(17, version, values, Day));
        Assert.True(HardwareErrors.FromEvent(16, version, values, Day)!.Fatal);
    }

    [Fact]
    public void Other_events_are_read_too()
    {
        Assert.Equal(new HardwareError(Day, true, "cpu", null, 1), HardwareErrors.FromEvent(18, 0, [3u, 1u, 2u, 0xF600610000015311UL], Day));
        Assert.Equal(new HardwareError(Day, false, "memory"), HardwareErrors.FromEvent(47, 0, [], Day));
        Assert.Equal("pcie", HardwareErrors.FromEvent(1, 0, [(uint)GraphicsCard.Length, GraphicsCard], Day)!.Kind);
        Assert.Equal("", HardwareErrors.FromEvent(1, 0, [], Day)!.Kind);
        Assert.Null(HardwareErrors.FromEvent(3, 0, [], Day)); // for information only
    }

    [Fact]
    public void Damaged_records_are_survived()
    {
        for (int length = 0; length < GraphicsCard.Length; length += 7) _ = HardwareErrors.ParseRecord(GraphicsCard.AsSpan(0, length), Day);
        var odd = (byte[])GraphicsCard.Clone();
        odd.AsSpan(128, 8).Fill(0xFF);
        _ = HardwareErrors.ParseRecord(odd, Day);
        Assert.Null(HardwareErrors.ParseRecord(new byte[500], Day));
    }

    private static CrashInfo Stop(params ulong[] parameters)
    {
        var c = new CrashInfo { BugCheck = 0x124, TimeUtc = Day, Parameters = parameters };
        c.Hardware = HardwareErrors.FromStop(c);
        return c;
    }

    [Fact]
    public void The_processor_is_not_blamed_for_a_device()
    {
        var crashes = Enumerable.Range(0, 6).Select(_ => Stop(4, 1, 0, 0)).ToList();
        Assert.All(crashes, c => Assert.Equal("crash.hint.whea.pcie", CrashAnalyzer.HintKey(c)));
        HardwareErrors.Attach(crashes, [new(Day.AddMinutes(1), false, "pcie", new(1, 2, 3, 4, 0, false)), new(Day.AddMinutes(2), true, "pcie", new(0x8086, 0x460D, 0, 1, 0, true)), new(Day.AddHours(3), true, "pcie", new(5, 6, 7, 0, 0, false))]);
        var suspect = Assert.Single(CrashInvestigator.Build(crashes, new CrashFacts { Dumps = 5, Behind = p => p.Device == 0x460D ? ["Intel Arc B580"] : [] }));
        Assert.Equal("pcie", suspect.Id);
        Assert.Equal("Intel Arc B580", suspect.Evidence.Single(e => e.Key == "pcieDevice").Args[0]);
    }

    [Fact]
    public void Each_kind_leads_to_its_own_part()
    {
        string Top(CrashInfo c) => CrashInvestigator.Build([c], new CrashFacts { Dumps = 5 })[0].Id;
        Assert.Equal("memory", Top(Stop(0, 1, 0xBE000000, 0x10091)));
        Assert.Equal("cpu", Top(Stop(0, 1, 0xBE000000, 0x801136)));
        var way = CrashInvestigator.Build([Stop(0, 1, 0xBEA00000, 0xE0B)], new CrashFacts { Dumps = 5 })[0];
        Assert.Equal("cpu", way.Id);
        Assert.Contains(way.Steps, s => s.Id == "mem.defaults"); // it may as well be the memory
    }

    [Fact]
    public void The_same_device_is_one_line()
    {
        var wifi = new PciPlace(0x168C, 0x42, 2, 0, 0, false);
        var g = HardwareErrors.Group([new(Day, false, "pcie", wifi), new(Day.AddHours(1), false, "pcie", wifi with { }), new(Day, true, "cache", null, 4)]);
        Assert.Equal([(true, 1), (false, 2)], g.Select(x => (x.Fatal, x.Count)));
        Assert.Equal(Day.AddHours(1), g[1].LastUtc);
    }

    // ---- stop codes without a word of explanation until now ----
    [Theory]
    [InlineData(0x19u, "driver")]
    [InlineData(0x1C7u, "memory")]
    [InlineData(0x01u, "driver")]
    [InlineData(0x18u, "driver")]
    [InlineData(0xBEu, "driver")]
    [InlineData(0xC4u, "driver")]
    [InlineData(0xCEu, "driver")]
    [InlineData(0xFCu, "driver")]
    [InlineData(0x24u, "storage")]
    [InlineData(0x51u, "storage")]
    [InlineData(0x77u, "storage")]
    [InlineData(0x7Bu, "storage")]
    [InlineData(0x113u, "gpu")]
    [InlineData(0x10Eu, "gpu")]
    [InlineData(0xEAu, "gpu")]
    [InlineData(0xFEu, "usb")]
    [InlineData(0x144u, "usb")]
    [InlineData(0x14Fu, "power")]
    [InlineData(0xC000021Au, "windows")]
    public void Common_codes_have_a_name_a_hint_and_a_plan(uint code, string suspect)
    {
        var c = new CrashInfo { BugCheck = CrashAnalyzer.Normalize(code), TimeUtc = Day };
        Assert.NotEqual("", CrashAnalyzer.Name(c.BugCheck));
        Assert.NotNull(CrashAnalyzer.HintKey(c));
        Assert.Equal(suspect, CrashInvestigator.Build([c], new CrashFacts { Dumps = 5 })[0].Id);
    }

    /// <summary>The keys are put together while Volt runs, so the search for missing texts does not see them.</summary>
    [Fact]
    public void Everything_that_can_be_said_has_a_text()
    {
        var keys = KnownDrivers.Kinds.Select(k => "drv.kind." + k).ToList();
        foreach (string k in new[] { "pcie", "memory", "cache", "core", "bus", "cpu", "unknown" }) keys.AddRange(["whea." + k, $"whea.{k}.advice"]);
        foreach (string k in new[] { "gpu", "system", "app", "missing", "stranger", "read", "instruction", "instruction.old", "heap", "stack", "itself", "runtime", "net", "net.other", "net.missing", "net.settings", "net.access", "net.memory" }) keys.Add("appcrash.kind." + k);
        uint[] codes = [0x01, 0x0A, 0x18, 0x19, 0x24, 0x44, 0x51, 0x77, 0x7B, 0x9C, 0x9F, 0xBE, 0xC1, 0xC4, 0xC9, 0xCE, 0xDE, 0xE2, 0xEA, 0xEF, 0xFC, 0xFE, 0x101, 0x10D, 0x10E, 0x113, 0x141, 0x144, 0x14F, 0x1C7, 0x20001, 0xC000021A];
        keys.AddRange(codes.Select(c => CrashAnalyzer.HintKey(c)!));
        var crashes = codes.Select(c => new CrashInfo { BugCheck = c, TimeUtc = Day, Parameters = [0, 0, 0, 0] }).Concat([Stop(4, 1, 0, 0), Stop(0, 1, 0xBE000000, 0x10091), Stop(0, 1, 0xBE000000, 0x801136), Stop(0, 1, 0xBEA00000, 0xE0B), Stop(5, 1, 0, 0)]).ToList();
        crashes[^5].Hardware = new(Day, true, "pcie", new(1, 2, 3, 4, 0, false));
        keys.AddRange(crashes.Select(c => CrashAnalyzer.HintKey(c)!));
        foreach (var s in CrashInvestigator.Build(crashes, new CrashFacts { Behind = _ => ["x"] }))
        {
            keys.Add("inv.suspect." + s.Id);
            keys.AddRange(s.Evidence.Select(e => "inv.ev." + e.Key));
            foreach (var step in s.Steps) keys.AddRange(["inv.step." + step.Id, $"inv.step.{step.Id}.why"]);
        }
        foreach (string language in new[] { "en", "ru" })
        {
            var texts = Localizer.Load(language);
            Assert.All(keys.Distinct(), k => Assert.True(texts.ContainsKey(k), $"{language}: {k}"));
        }
    }

    [Theory]
    [InlineData("rtwlane.sys", "Realtek", "wifi")]
    [InlineData("Netwtw10.sys", "Intel", "wifi")]
    [InlineData("nvlddmkm.sys", "NVIDIA", "graphics")]
    [InlineData("vgk.sys", "Riot Vanguard", "anticheat")]
    public void Drivers_are_called_by_what_they_are_for(string file, string maker, string kind) => Assert.Equal((maker, kind), KnownDrivers.Of(file));

    [Fact]
    public void Drivers_nobody_knows_are_not_guessed()
    {
        foreach (string file in new[] { "tcpip.sys", "example.sys", "ntfs.sys", "" }) Assert.Null(KnownDrivers.Of(file));
        Assert.Equal("example-none.sys", Volt.Desktop.ViewModels.CrashRow.Named("example-none.sys"));
        Assert.StartsWith("rtwlane.sys (Realtek", Volt.Desktop.ViewModels.CrashRow.Named("rtwlane.sys"));
    }
}
