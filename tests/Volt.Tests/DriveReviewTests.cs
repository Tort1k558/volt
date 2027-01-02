using System.Text.Json;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.ViewModels;
using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>From the review before beta.40. Numbers of real drives (github.com/linuxhw/SMART, CC-BY-4.0), no serial numbers; what is made up says so.</summary>
public class DriveReviewTests
{
    private static DiskDetail Disk(string model, string media, long gb, params SmartAttribute[] smart) => new() { Model = model, MediaType = media, Interface = "SATA", Health = "healthy", SizeBytes = gb * 1_000_000_000, Smart = [.. smart], PowerOnHours = 20000, ReliabilityAvailable = true };
    private static SmartAttribute A(int id, long raw, int value = 100, int limit = 0, bool prefail = false, int? worst = null) => new(id, DiskDetails.AttributeName(id), value, worst ?? value, limit, raw, prefail);

    // ---- a number that cannot be a count ----
    [Theory]
    [InlineData("ST3250620AS", "HDD", 250, 197, 0xFFFFFFFF)]
    [InlineData("MAXTOR STM3160215AS", "HDD", 160, 198, 0xFFFFFFFD)]
    [InlineData("ST1000NM0011", "HDD", 1000, 197, 0xFFFFFF080000)]
    [InlineData("KINGSTON SNS4151S316GD", "SSD", 16, 197, 0x64646464)]
    [InlineData("TS120GSSD25D-M", "SSD", 120, 198, 10484707104)]
    [InlineData("INTENSO SATA III SSD", "SSD", 120, 196, 195466849575)] // was "24871 reallocation events" from the lower half
    public void What_cannot_be_read_is_not_healthy_and_no_alarm(string model, string media, long gb, int id, long raw)
    {
        var d = Disk(model, media, gb, A(5, 0), A(id, raw, 1));
        var v = DiskVerdict.Of(d);
        Assert.Equal((HealthLevel.NotChecked, true, "unsure"), (v.Level, v.Unsure, v.Act));
        Assert.Equal(DiskDetails.AttributeName(id), Assert.Single(v.Reasons).Args[0]);

        // All checks and the report, "My PC", and the page of the drives say the same.
        var all = new List<HealthItem>();
        HealthCheck.Storage(all, [d, new DiskDetail { Model = "Good", Health = "healthy", Smart = [A(5, 0)], ReliabilityAvailable = true, DiskNumber = 1 }]);
        var item = Assert.Single(all);
        Assert.Equal(("disk.unsure", HealthLevel.NotChecked), (item.Key, item.Level)); // and not "all 2 drives healthy"
        Assert.Equal(("disk.unsure", HealthLevel.NotChecked), (HealthCheck.OfDrive(d).Key, HealthCheck.OfDrive(d).Level));
        Assert.Equal(["drives"], HealthOrder.UncheckedOf(item));
        var row = new HealthRow(item);
        var card = new DiskCard(d, elevated: true);
        Assert.Contains(model, row.Title);
        Assert.Equal((Loc.T("disk.health.unsure"), "none", "?"), (card.Health, card.HealthKind, card.HealthSymbol));
        Assert.Contains(DiskCard.Explain(v.Reasons[0]), row.Detail);
        Assert.NotEqual(Loc.T("disk.act.none"), card.Act);
        Assert.Empty(card.Problems); // these stand beside the sign of a warning
        Assert.Single(card.Unread);

        // A real sign beside it is stronger.
        d.Smart.Add(A(187, 4));
        Assert.Equal(HealthLevel.Warning, DiskVerdict.Of(d).Level);
        Assert.DoesNotContain(DiskVerdict.Of(d).Reasons, r => r.Key == "unreadable");
    }

    // ---- packed numbers ----
    [Theory]
    [InlineData("HGST HTS545050A7E380", "HDD", 500, 5, 0x56970B0, 28848L)]
    [InlineData("ST12000VN0007-2GS116", "HDD", 12000, 5, 0x17980, 96640L)] // rated 76: no packing, and the lower half said 31104
    [InlineData("WDC WD10SPZX-60Z10T1", "HDD", 1000, 5, 0x27680, 161408L)]
    [InlineData("Crucial_CT240M500SSD1", "SSD", 240, 5, 0x10000, 65536L)]   // the lower half is empty: bad blocks passed as none
    [InlineData("M4-CT128M4SSD2", "SSD", 128, 5, 0x20000, 131072L)]
    [InlineData("HGST HTS545050A7E380", "HDD", 500, 187, 0xD00430000, 0L)]  // was "55,838,965,760 errors", rated 100
    [InlineData("SAMSUNG HD320KJ", "HDD", 320, 187, 0xA007F, 127L)]          // rated 1
    [InlineData("WDC WD5003ABYX-70WERA0", "HDD", 500, 187, 0x1EF54, 126804L)]
    [InlineData("HTS547575A9E384", "HDD", 750, 184, 0x20000, 2L)]           // rated 98
    [InlineData("TOSHIBA DT01ACA100", "HDD", 1000, 184, 0x260000, 38L)]     // rated 62
    [InlineData("MB0500EAMZD", "HDD", 500, 184, 854, 854L)]
    [InlineData("ST3000DM001-9YN166", "HDD", 3000, 198, 0x3A5900001232, 4658L)]
    public void The_right_part_of_a_packed_number_is_counted(string model, string media, long gb, int id, long raw, long errors) => Assert.Equal(errors, DiskVerdict.Count(Disk(model, media, gb), A(id, raw)));

    // ---- used up ----
    [Theory]
    [InlineData(202, 100, null, HealthLevel.Warning)] // CT1000BX500SSD1, statistics of its like: 210 % used
    [InlineData(202, 0, null, HealthLevel.Ok)]        // CT120BX500SSD1, 36 % used
    [InlineData(233, 0, null, HealthLevel.Warning)]   // SHGS31-1000GS-2, 106 to 117 % used
    [InlineData(231, 1, null, HealthLevel.Ok)]        // ADATA SP800, 23 % used
    [InlineData(233, 0, 12, HealthLevel.Ok)]          // what the drive tells of its wear goes before it (made up)
    public void Rated_zero_can_mean_used_up(int id, long raw, int? used, HealthLevel level)
    {
        var d = Disk("Example SSD", "SSD", 1000, A(5, 0), A(id, raw, 0, 1));
        d.WearPercent = used;
        Assert.Equal(level, DiskVerdict.Of(d).Level);
    }

    [Fact]
    public void A_limit_at_half_of_the_life_is_no_warning()
    {
        var d = Disk("TS128GSSD360S", "SSD", 128, A(169, 42, 42, 50));
        d.WearPercent = 63;
        Assert.Equal(HealthLevel.Ok, DiskVerdict.Of(d).Level);
        d.WearPercent = null;
        Assert.Equal(HealthLevel.Warning, DiskVerdict.Of(d).Level);
        Assert.Equal(HealthLevel.Problem, DiskVerdict.Of(Disk("INTEL SSDSA2BW160G3", "SSD", 160, A(184, 74, 26, 90))).Level); // its own limit, whatever it counts
    }

    [Theory]
    [InlineData(99, 99, HealthLevel.Ok)] // APPLE SSD AP0128N, 1 % used
    [InlineData(98, 99, HealthLevel.Warning)]
    [InlineData(10, 10, HealthLevel.Warning)]
    public void Spare_blocks_at_a_high_limit(int spare, int limit, HealthLevel level) =>
        Assert.Equal(level, DiskVerdict.Of(new DiskDetail { Model = "X", MediaType = "SSD", Interface = "NVMe", Health = "healthy", Nvme = new(0, 40, spare, limit, 3, 1, 1, 1, 1, 1, 0, 0, 0, 0) }).Level);

    // ---- notes of beta.39, and back ----
    private static readonly DateTime Start = new(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
    private static DriveRecord Old(string model, long gb, params (int Day, int Id, long Raw)[] notes) => JsonSerializer.Deserialize<DriveRecord>(JsonSerializer.Serialize(new DriveRecord // through the file, as it is written
    {
        Model = model, Size = gb * 1_000_000_000, LastUtc = Start.AddDays(notes[^1].Day), LastHours = 20000,
        Notes = [.. notes.Select(n => new DriveNote(Start.AddDays(n.Day), 19000 + n.Day * 10, new() { [DiskDetails.AttributeName(n.Id)] = n.Raw }))],
    }))!;

    [Theory]
    [InlineData("FUJITSU MHV2100BH", 100, 5, 0x7D000000000, 0x7D000000000, null)]    // the same: no news
    [InlineData("FUJITSU MHV2100BH", 100, 5, 0x7D000000000, 0x7CF00010001, 1L)]      // raw it has become less, and it is the first bad sector
    [InlineData("HGST HTS545050A7E380", 500, 5, 8, 0x30010, 16L)]                    // from a small to a packed number
    [InlineData("HGST HTS545050A7E380", 500, 187, 0xD00430000, 0xD00440000, null)]   // only the upper part moves
    [InlineData("ST3250620AS", 250, 197, 0xFFFFFFFE, 0xFFFFFFFF, null)]              // cannot be read
    [InlineData("ST2000DM001", 2000, 197, 0, 24, 24L)]
    public void Notes_of_beta39_are_understood(string model, long gb, int id, long before, long now, long? grownTo)
    {
        List<DriveRecord> known = [Old(model, gb, (0, id, before), (50, id, before))];
        var d = Disk(model, "HDD", gb, A(id, now));
        d.PowerOnHours = 20100;
        DriveMemory.Note([d], known, Start.AddDays(55));
        Assert.Equal(Start, Assert.Single(known).Notes[0].Utc); // the same drive, known since then
        Assert.Equal(grownTo, d.Trend!.Grown.Count == 0 ? null : d.Trend.Grown[0].To);
        Assert.Equal(now, known[0].Notes[^1].Counts[DiskDetails.AttributeName(id)]); // as beta.39 would have written it: it finds no growth in it later
    }

    [Fact]
    public void A_warning_of_beta39_is_not_lost()
    {
        List<DriveRecord> known = [Old("ST2000DM001", 2000, (0, 5, 8), (50, 5, 24))];
        var d = Disk("ST2000DM001", "HDD", 2000, A(5, 24));
        d.PowerOnHours = 20100;
        DriveMemory.Note([d], known, Start.AddDays(55));
        Assert.True(DiskVerdict.Of(d).Growing);
    }

    /// <summary>Minutes since it was made: it fitted no record, got a new one at every look, and the notes of the other drives went.</summary>
    [Fact]
    public void A_drive_that_counts_minutes_keeps_one_record_and_drives_out_nobody()
    {
        List<DriveRecord> known = [];
        DiskDetail Good() { var g = Disk("ST2000DM001", "HDD", 2000, A(5, 8)); g.PowerOnHours = 20000; return g; }
        DriveMemory.Note([Good()], known, Start);
        DiskDetail Minutes(int look) { var m = Disk("TOSHIBA MK1661GSYN", "HDD", 160, A(5, look < 90 ? 0 : 8)); m.PowerOnHours = null; m.CounterHours = 600_000 + look * 10; return m; }
        for (int look = 0; look < 90; look++) DriveMemory.Note([Minutes(look)], known, Start.AddMinutes(look * 10));
        Assert.Equal(["ST2000DM001", "TOSHIBA MK1661GSYN"], known.Select(r => r.Model).Order());
        var worse = Minutes(90);
        DriveMemory.Note([worse], known, Start.AddMinutes(900));
        Assert.Equal(8, Assert.Single(worse.Trend!.Grown).To);
    }
}
