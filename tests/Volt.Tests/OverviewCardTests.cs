using Volt.Desktop.ViewModels;

namespace Volt.Tests;

public class OverviewCardTests
{
    [Fact]
    public void A_drive_shows_its_temperature_unless_something_is_wrong_with_it()
    {
        Assert.Equal("46 °C", OverviewViewModel.DriveText(healthy: true, "Windows: healthy", "46 °C"));
        Assert.Equal("Windows: healthy", OverviewViewModel.DriveText(healthy: true, "Windows: healthy", null));
        Assert.Equal("Failing", OverviewViewModel.DriveText(healthy: false, "Failing", "46 °C")); // the warning must not hide behind a number
    }
}
