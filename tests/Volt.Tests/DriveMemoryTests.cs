using Volt.Desktop.ViewModels;
using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>
/// "Should I worry?" (superuser.com/questions/384095, 1058592, 1936600). Eight bad sectors since years are a scar, eight new ones in a
/// week are the beginning of the end, and only somebody who remembers the numbers can tell.
/// </summary>
public class DriveMemoryTests
{
    private static readonly DateTime Start = new(2026, 9, 1, 12, 0, 0, DateTimeKind.Utc);
    private readonly List<DriveRecord> _known = [];

    /// <summary>A Seagate as it really looks: enormous numbers at 1, 7 and 195, which mean nothing.</summary>
    private static DiskDetail Drive(long hours, long bad = 0, long pending = 0, long cable = 0, string model = "ST2000DM008-2FR102", long size = 2000398934016) => new()
    {
        Model = model, Interface = "SATA", MediaType = "HDD", Health = "healthy", SizeBytes = size, PowerOnHours = hours, ReliabilityAvailable = true, PredictFailure = false,
        Smart = [A(1, 146503128 + hours), A(5, bad), A(7, 78204512 + hours), A(9, hours), A(187, 0), A(195, 146503128), A(197, pending), A(198, pending), A(199, cable)],
    };
    private static SmartAttribute A(int id, long raw) => new(id, DiskDetails.AttributeName(id), 100, 100, 10, raw);

    /// <summary>The PC runs eight hours a day.</summary>
    private DiskDetail Day(int day, long bad = 0, long pending = 0, long cable = 0)
    {
        var d = Drive(20000 + day * 8, bad, pending, cable);
        DriveMemory.Note([d], _known, Start.AddDays(day));
        return d;
    }

    [Fact]
    public void Numbers_that_grow_are_told_with_their_growth()
    {
        Assert.Equal("watch", DiskVerdict.Of(Day(0, bad: 8)).Act); // nothing to compare with yet
        Day(5, bad: 8);
        var v = DiskVerdict.Of(Day(12, bad: 24));
        Assert.Equal((HealthLevel.Warning, "growing", true), (v.Level, v.Act, v.Growing));
        var reason = Assert.Single(v.Reasons); // and not a second time as "24, should be 0"
        Assert.Equal(["Reallocated Sectors Count", 8L, 24L, Start], reason.Args);
        Assert.Contains("24", DiskCard.Explain(reason));
        var item = HealthCheck.OfDrive(Day(12, bad: 24));
        Assert.Equal(("disk.grown", HealthLevel.Warning), (item.Key, item.Level));
    }

    [Fact]
    public void Old_errors_that_stay_as_they_are_frighten_nobody()
    {
        foreach (int day in new[] { 0, 10, 20 }) Assert.Equal("watch", DiskVerdict.Of(Day(day, bad: 8)).Act);
        var d = Day(40, bad: 8);
        var v = DiskVerdict.Of(d);
        Assert.Equal(("settled", true), (v.Act, v.Settled));
        var item = HealthCheck.OfDrive(d);
        Assert.Equal(("disk.settled", HealthLevel.Info), (item.Key, item.Level));
        var card = new DiskCard(d, elevated: true);
        Assert.Equal(("info", "✓", 100d), (card.HealthKind, card.LifeText, card.LifeLeft)); // no sign of warning next to "no need to act"
        Assert.Equal(Volt.Desktop.Infrastructure.Loc.T("disk.settledShort"), card.LifeCaption);
        Assert.Contains(Start.ToLocalTime().ToString("d", Volt.Desktop.Infrastructure.Loc.Instance.Localizer.Culture), card.Act);
        Assert.Equal("growing", DiskVerdict.Of(Day(41, bad: 9)).Act); // it begins again
        Assert.Equal("settled", DiskVerdict.Of(Day(80, bad: 9)).Act);
    }

    [Fact]
    public void Data_that_cannot_be_read_now_stay_a_warning_however_old()
    {
        Day(0, pending: 2);
        var v = DiskVerdict.Of(Day(60, pending: 2));
        Assert.Equal((HealthLevel.Warning, "watch", false), (v.Level, v.Act, v.Settled));
    }

    [Fact]
    public void A_drive_that_was_on_the_shelf_has_proved_nothing()
    {
        var first = Drive(20000, bad: 8);
        DriveMemory.Note([first], _known, Start);
        var later = Drive(20005, bad: 8);
        DriveMemory.Note([later], _known, Start.AddDays(90));
        Assert.False(DiskVerdict.Of(later).Settled);
    }

    /// <summary>The count of the cable never goes back, so an old one frightens for nothing, and nobody was told about new ones.</summary>
    [Fact]
    public void New_errors_on_the_way_point_to_the_cable()
    {
        Assert.Equal(HealthLevel.Ok, DiskVerdict.Of(Day(0, cable: 300)).Level);
        Assert.Equal(HealthLevel.Ok, DiskVerdict.Of(Day(3, cable: 302)).Level);
        var d = Day(9, cable: 420);
        var v = DiskVerdict.Of(d);
        Assert.Equal((HealthLevel.Warning, "cable"), (v.Level, v.Act));
        Assert.Contains("120", DiskCard.Explain(Assert.Single(v.Reasons)));
        Assert.Equal("disk.cable", HealthCheck.OfDrive(d).Key);
        Assert.Equal("none", DiskVerdict.Of(Day(60, cable: 420)).Act); // the cable was replaced
    }

    [Fact]
    public void Enormous_numbers_of_some_makers_are_no_errors()
    {
        Day(0);
        Assert.Equal((HealthLevel.Ok, "none"), DiskVerdict.Of(Day(50)) is var v ? (v.Level, v.Act) : default);
        Assert.Single(_known[0].Notes); // and they are not written down again every day
    }

    [Fact]
    public void Another_drive_of_the_same_model_is_not_accused()
    {
        Day(0, bad: 0);
        var used = Drive(41000, bad: 16); // bought used and built in: more hours than a week has
        DriveMemory.Note([used], _known, Start.AddDays(7));
        Assert.Equal("watch", DiskVerdict.Of(used).Act);
        Assert.Equal(2, _known.Count);
        var younger = Drive(100, bad: 16);
        DriveMemory.Note([younger], _known, Start.AddDays(8));
        Assert.Equal("watch", DiskVerdict.Of(younger).Act);
        // Two equal ones at once cannot be told apart for certain.
        DiskDetail a = Drive(20100, bad: 1), b = Drive(20101, bad: 9);
        Assert.False(DriveMemory.Note([a, b], _known, Start.AddDays(9)));
        Assert.Null(a.Trend);
    }

    [Fact]
    public void An_nvme_drive_is_watched_as_well()
    {
        DiskDetail Nvme(long hours, long errors) => new() { Model = "Samsung SSD 970 EVO", Interface = "NVMe", MediaType = "SSD", Health = "healthy", SizeBytes = 500107862016, PowerOnHours = hours, WearPercent = 12, Nvme = new(0, 45, 100, 10, 12, 1, 1, 1, hours, 74, errors, 2841, 0, 0) };
        DriveMemory.Note([Nvme(5000, 1)], _known, Start);
        var d = Nvme(5040, 7);
        DriveMemory.Note([d], _known, Start.AddDays(6));
        Assert.Equal("growing", DiskVerdict.Of(d).Act);
        Assert.Contains(Volt.Desktop.Infrastructure.Loc.T("disk.mediaErrors"), DiskCard.Explain(DiskVerdict.Of(d).Reasons[0]));
        // Unsafe shutdowns and entries in the error log (superuser.com/questions/1789164) are not errors of the drive.
        Assert.Equal("none", DiskVerdict.Of(Nvme(1, 0)).Act);
    }

    [Fact]
    public void The_file_is_read_again_and_a_broken_one_begins_anew()
    {
        using var dir = new TempDir();
        string file = Path.Combine(dir.Path, "drives.json");
        try
        {
            DriveMemory.StateFile = file;
            var d = Drive(20000, bad: 8);
            DriveMemory.Note([d]);
            Assert.NotNull(d.Trend);
            Assert.Contains("ST2000DM008", File.ReadAllText(file));
            var next = Drive(20001, bad: 12);
            DriveMemory.Note([next]);
            Assert.True(DiskVerdict.Of(next).Growing);
            File.WriteAllText(file, "{ cut off");
            DriveMemory.Note([Drive(20002, bad: 12)]);
            Assert.StartsWith("[", File.ReadAllText(file));
        }
        finally { DriveMemory.StateFile = null; }
    }

    [Theory]
    [InlineData("now")]
    [InlineData("growing")]
    [InlineData("cable")]
    [InlineData("wear")]
    [InlineData("watch")]
    [InlineData("settled")]
    [InlineData("none")]
    public void Every_sentence_exists(string act) => Assert.True(Volt.Desktop.Infrastructure.Loc.Instance.Localizer.Has("disk.act." + act));

    [Fact]
    public void Every_drive_gets_one_sentence()
    {
        Assert.Equal("now", DiskVerdict.Of(new() { Health = "critical" }).Act);
        Assert.Equal("wear", DiskVerdict.Of(new() { Health = "healthy", MediaType = "SSD", WearPercent = 95 }).Act);
        Assert.Equal("", DiskVerdict.Of(new() { Health = "unknown" }).Act);
        Assert.False(new DiskCard(new() { Model = "x", Health = "healthy" }, elevated: false).HasAct); // "nothing to do" would be a promise without the counters
    }
}
