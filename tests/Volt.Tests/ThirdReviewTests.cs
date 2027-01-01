using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Volt.Core.Analysis;
using Volt.Desktop.ViewModels;
using Volt.Windows.Drivers;
using Volt.Windows.Inventory;
using Volt.Windows.Recovery;

namespace Volt.Tests;

/// <summary>Found in the review before beta.34.</summary>
public class ThirdReviewTests
{
    // ---- file recovery ----
    private static byte[] Photo()
    {
        var dots = new byte[640 * 480];
        new Random(5).NextBytes(dots);
        var encoder = new JpegBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(640, 480, 96, 96, PixelFormats.Gray8, null, dots, 640)));
        var to = new MemoryStream();
        encoder.Save(to);
        return to.ToArray();
    }

    /// <summary>A drive that could not be read at one place since the search ended.</summary>
    private sealed class Failing(byte[] data) : IBlockSource
    {
        public int Reads;
        public long Length => data.Length;
        public long BadBytes { get; init; }
        public void Read(long offset, Span<byte> buffer) { Interlocked.Increment(ref Reads); data.AsSpan((int)offset, buffer.Length).CopyTo(buffer); }
        public void Dispose() { }
    }

    /// <summary>The search found the drive sound. What it still gives afterwards belongs to the files that are saved.</summary>
    [Theory]
    [InlineData(0, true)]
    [InlineData(4096, false)]
    public async Task A_drive_that_begins_to_fail_after_the_search_is_not_read_for_little_pictures(long bad, bool drawn)
    {
        byte[] photo = Photo();
        using var drive = new Failing(photo) { BadBytes = bad };
        var page = new RecoveryViewModel(null!);
        await page.ShowListAsync("newest", [.. Enumerable.Range(0, 3).Select(i => new LostFile { Name = $"{i}.jpg", Size = photo.Length, State = LostState.Whole, Source = LostSource.FileTable, Blocks = drive, Extents = [new(0, photo.Length)] })]);
        page.Current = null; // the large picture is asked for by the user
        await Task.Delay(500);
        int before = drive.Reads;
        foreach (var row in page.Rows) _ = row.Thumb;
        for (int i = 0; i < (drawn ? 400 : 30) && page.Rows[^1].Thumb is null; i++) await Task.Delay(50);
        Assert.Equal(drawn, page.Rows[^1].Thumb is not null);
        if (!drawn) Assert.Equal(before, drive.Reads);
    }

    /// <summary>Somebody ticks fifty files, searches thoroughly to find the rest, and saves: the fifty were no longer among them.</summary>
    [Fact]
    public async Task What_was_ticked_stays_ticked_after_a_thorough_search()
    {
        string image = Path.Combine(Path.GetTempPath(), $"volt-ticks-{Guid.NewGuid():N}.img");
        try
        {
            var all = new byte[8 << 20];
            byte[] photo = Photo();
            photo.CopyTo(all, 1 << 20);
            photo.CopyTo(all, 4 << 20);
            await File.WriteAllBytesAsync(image, all);
            var page = new RecoveryViewModel(null!);
            await page.ScanAsync(image);
            Assert.True(page.HasResult, page.Status);
            await page.ShowAsync("");
            page.FilterText = "jpg";
            for (int i = 0; i < 200 && page.Rows.Count(r => r.File is not null) < 2; i++) await Task.Delay(25);
            var one = page.Rows.First(r => r.File is not null).File!;
            page.Select([one], true);
            string chosen = page.SaveText;
            await page.ScanAsync(image, thorough: true);
            Assert.True(page.HasResult && !page.CanDeepen);
            Assert.Equal(chosen, page.SaveText);
            page.Shutdown();
        }
        finally { File.Delete(image); }
    }

    // ---- what a device is ----
    private static readonly Lazy<DeviceNames> Names = new(() =>
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Volt.slnx"))) dir = dir.Parent;
        return new DeviceNames(Path.Combine(dir!.FullName, "src", "Volt.Desktop", "Catalog", "devices.gz"));
    });

    /// <summary>A sound chip and a card in a slot may have the same number: that of an Intel display output is the one of an old LPC controller.</summary>
    [Fact]
    public void A_sound_chip_does_not_get_the_name_of_another_device()
    {
        var d = Names.Value.Of([@"HDAUDIO\FUNC_01&VEN_8086&DEV_2812&SUBSYS_80860101"]);
        Assert.Equal(("Intel", "", "audio"), (d.Maker, d.Model, d.Kind));
    }

    /// <summary>A wrong name is worse than none.</summary>
    [Theory]
    [InlineData("media", @"PCI\VEN_8086&DEV_9A19", @"PCI\VEN_8086&CC_0480")] // the camera of a laptop, not its sound
    [InlineData("audio", @"PCI\VEN_1022&DEV_15E2", @"PCI\VEN_1022&CC_0480")]
    [InlineData("", @"PCI\VEN_1022&DEV_15E4", @"PCI\VEN_1022&CC_1180")] // sensors for turning the screen
    [InlineData("thermal", @"PCI\VEN_8086&DEV_9A03", @"PCI\VEN_8086&CC_1180")]
    [InlineData("chipsetlink", @"PCI\VEN_8086&DEV_A0E0", @"PCI\VEN_8086&CC_0780")]
    [InlineData("serial", @"PCI\VEN_1C00&DEV_3253", @"PCI\VEN_1C00&CC_0700")] // a card with two serial ports
    [InlineData("serial", @"USB\VID_2341&PID_0043", @"USB\Class_02&SubClass_02&Prot_01", @"USB\Class_02")]
    [InlineData("network", @"USB\VID_0BDA&PID_8153", @"USB\Class_02&SubClass_06&Prot_00", @"USB\Class_02")]
    [InlineData("bluetooth", @"USB\VID_8087&PID_0026", @"USB\Class_E0&SubClass_01&Prot_01", @"USB\Class_E0")]
    [InlineData("network", @"USB\VID_18D1&PID_4EE3", @"USB\Class_E0&SubClass_01&Prot_03", @"USB\Class_E0")] // a phone that shares its connection
    public void The_kind_is_told_only_when_the_codes_tell_it(string kind, params string[] ids) => Assert.Equal(kind, Names.Value.Of(ids).Kind);

    /// <summary>Bluetooth devices carry their address in their code, and it is meant for a forum.</summary>
    [Fact]
    public void The_address_of_a_bluetooth_device_is_not_copied()
    {
        var card = new DriverCard(new("Headphones", "", "", "", "", true, 28) { Ids = [@"BTHENUM\Dev_A1B2C3D4E5F6"] }, null);
        Assert.DoesNotContain("A1B2C3", card.Code, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith(@"BTHENUM\", card.Code);
        Assert.DoesNotContain("A1B2C3", DriverInventory.DeviceIdWithoutInstance(@"BTHLE\DEV_A1B2C3D4E5F6\7&1A2B&0&A1B2C3D4E5F6"), StringComparison.OrdinalIgnoreCase); // stands in the report
        Assert.Equal(@"PCI\VEN_8086&DEV_A0F0", new DriverCard(new("X", "", "", "", "", true, 28) { Ids = [@"PCI\VEN_8086&DEV_A0F0"] }, null).Code);
    }

    // ---- offers ----
    private const string Id = @"PCI\VEN_10EC&DEV_8168";
    private static readonly DateTime May = new(2026, 5, 12);
    private static DriverOffer Offer(string title, string cls = "Net", string id = Id) => new("1", title, "", cls, May, "", 1) { HardwareId = id };
    private static InstalledDriver Mine(string version, string date, int code = 0) => new("Card", [Id], version, date, code);

    /// <summary>"Extension" adds settings to a driver and has numbers of its own: it is neither newer nor older, and no driver for a device without one.</summary>
    [Fact]
    public void An_extension_is_not_compared_with_the_driver_itself()
    {
        Assert.Equal("unknown", OfferJudge.Of(Offer("Realtek - Extension - 1.0.0.7", "Extension"), [Mine("10.60.1.1", "2025-01-01")]).Key);
        Assert.Equal("unknown", OfferJudge.Of(Offer("Realtek - Extension - 1.0.0.7", "Extension"), [Mine("", "", 28)]).Key);
    }

    [Theory]
    [InlineData("HP Inc. - System - 1.2.3.4", "System", @"UEFI\RES_{6B2C7E1A-0000-0000-0000-000000000000}")]
    [InlineData("Dell, Inc. Firmware Update (1.14.0)", "", "")]
    [InlineData("LENOVO - BIOS - 1.52", "", "")]
    public void Firmware_is_known_by_more_than_one_word(string title, string cls, string id) => Assert.Equal("firmware", OfferJudge.Of(Offer(title, cls, id), []).Key);

    [Fact]
    public void The_same_version_written_shorter_is_the_same()
    {
        var now = Mine("2.1.3.0", "2026-05-12");
        Assert.Equal("unknown", OfferJudge.Of(Offer("Realtek - Net - 2.1.3"), [now]).Key); // was called older
        Assert.Equal("newer", OfferJudge.Of(Offer("Realtek - Net - 2.1.4"), [now]).Key);
    }

    [Fact]
    public void Two_cards_of_one_kind_with_different_drivers_do_not_hide_each_other()
    {
        InstalledDriver old = Mine("2.0.0.0", "2025-01-01"), recent = Mine("3.0.0.0", "2026-12-01");
        Assert.Equal("mixed", OfferJudge.Of(Offer("Realtek - Net - 2.5.0.0"), [old, recent]).Key);
        Assert.Equal("mixed", OfferJudge.Of(Offer("Realtek - Net - 2.5.0.0"), [recent, old]).Key);
    }

    // ---- sound ----
    [Fact]
    public void A_silent_program_is_not_accused_of_taking_the_output()
    {
        SoundState With(params SoundStream[] s) => new(true, [new("a", "Speakers", true, false, 1, false, 0)], s) { Taken = true };
        Assert.Equal("", SoundReport.Judge(With(new("browser", "a", 1, false, 0), new("player", "a", 1, false, 0))).Program);
        Assert.Equal("player", SoundReport.Judge(With(new("browser", "a", 1, false, 0), new("player", "a", 1, false, 0.3))).Program);
        Assert.Equal("player", SoundReport.Judge(With(new SoundStream("player", "a", 1, false, 0))).Program);
    }
}
