using Volt.Desktop.ViewModels;
using Volt.Windows.Inventory;

namespace Volt.Tests;

public class DriveCauseTests
{
    [Fact]
    public void A_slower_link_is_named_whatever_the_verdict()
    {
        string text = DiskSpeedViewModel.Cause("ok", new(3, 4, 4, 4), encrypted: true);
        Assert.Contains("PCIe 4.0 ×4", text);
        Assert.Contains("PCIe 3.0 ×4", text);
        Assert.Contains("×2", DiskSpeedViewModel.Cause("slow", new(4, 4, 2, 4), false));
        Assert.Equal("", DiskSpeedViewModel.Cause("ok", new(4, 4, 4, 4), encrypted: true)); // a fast drive needs no excuse
        Assert.Equal("", DiskSpeedViewModel.Cause("slow", null, encrypted: false));
    }

    [Theory]
    [InlineData("slow", true)]
    [InlineData("slowSmall", true)]
    [InlineData("uneven", false)]
    [InlineData("unknown", false)]
    public void Encryption_is_named_only_where_it_explains_something(string verdict, bool named) => Assert.Equal(named, DiskSpeedViewModel.Cause(verdict, null, encrypted: true).Contains("BitLocker"));

    [Fact]
    public void Windows_can_be_asked_about_encryption()
    {
        _ = DriveEncryption.Protected(Path.GetPathRoot(Environment.SystemDirectory)!);
        Assert.Null(DriveEncryption.Protected(@"?:\"));
        // With a wrong name every drive would silently count as not encrypted.
        Assert.Equal(0, DriveEncryption.PSGetPropertyKeyFromName(DriveEncryption.Property, out _));
        Assert.Null(PciLink.OfDrive("nonsense"));
    }
}
