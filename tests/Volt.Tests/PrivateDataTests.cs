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
    public void Names_of_people_and_pcs_are_cut_out(string text, string expected) => Assert.Equal(expected, PrivateData.Clean(text, "ivan", "DESKTOP-4F2K"));

    [Fact]
    public void Ordinary_words_as_account_names_do_not_spoil_the_report() => Assert.Equal("Intel user mode, Max 5 Hz", PrivateData.Clean("Intel user mode, Max 5 Hz", "User", "INTEL", "Ma", ""));
}
