using Volt.Desktop.Services;

namespace Volt.Tests;

public class PrivateDataTests
{
    [Theory]
    [InlineData("Ivan's headphones", "•••'s headphones")]
    [InlineData("Наушники (IVAN)", "Наушники (•••)")]
    [InlineData(@"HP LaserJet on \\OFFICE-7\print", @"HP LaserJet on \\•••\print")]
    [InlineData(@"C:\Users\Ivan Petrov\Games\game.exe", @"C:\Users\•••\Games\game.exe")]
    [InlineData(@"d:\users\someone", @"d:\users\•••")]
    [InlineData("DESKTOP-4F2K, Realtek", "•••, Realtek")]
    [InlineData("Ivanovo monitor, Divan", "Ivanovo monitor, Divan")] // only whole words
    [InlineData(@"\\.\PhysicalDrive0", @"\\.\PhysicalDrive0")]
    [InlineData("AMD Ryzen 5 3600 · RX 6700 XT", "AMD Ryzen 5 3600 · RX 6700 XT")]
    [InlineData("", "")]
    [InlineData("OneDrive Reporting Task-S-1-5-21-3623811015-3361044348-30300820-1013", "OneDrive Reporting Task-•••")]
    public void Names_of_people_and_pcs_are_cut_out(string text, string expected) => Assert.Equal(expected, PrivateData.Clean(text, "ivan", "DESKTOP-4F2K"));

    [Fact]
    public void A_PC_named_after_its_owner_leaves_no_piece_behind() => Assert.Equal("on •••", PrivateData.Clean("on ANNA-PC", "anna", "ANNA-PC"));

    [Fact]
    public void Ordinary_words_as_account_names_do_not_spoil_the_report() => Assert.Equal("Intel user mode, Max 5 Hz", PrivateData.Clean("Intel user mode, Max 5 Hz", "User", "INTEL", "Ma", ""));

    [Fact]
    public void Bluetooth_devices_named_after_their_owner_are_cut_out()
    {
        string[] names = PrivateData.Longest(["AirPods Pro", "AirPods Pro \u2014 Анна", "airpods pro"]);
        Assert.Equal(["AirPods Pro \u2014 Анна", "AirPods Pro"], names);
        Assert.Equal("Наушники (••• Stereo)", PrivateData.Clean("Наушники (AirPods Pro \u2014 Анна Stereo)", names));
        Assert.Equal("Realtek Audio", PrivateData.Clean("Realtek Audio", names));
        Assert.Equal("Realtek Audio", PrivateData.Clean("Realtek Audio", []));
    }

    [Theory]
    [InlineData(@"BTHENUM\DEV_A1B2C3D4E5F6\7&1&0", true)]
    [InlineData(@"BTHLE\DEV_A1B2C3D4E5F6\7&1&0", true)]
    [InlineData(@"BTHENUM\{0000110B-0000-1000-8000-00805F9B34FB}_VID\7", false)] // a service, named by Windows
    [InlineData(@"BTH\MS_BTHBRB\6&1", false)]
    [InlineData(null, false)]
    public void Only_paired_devices_have_names_of_people(string? id, bool paired) => Assert.Equal(paired, PrivateData.IsPaired(id));

    [Fact]
    public void Asking_for_the_names_never_fails() => Assert.NotNull(PrivateData.BluetoothNames());
}
