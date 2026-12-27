using Volt.Windows.Sources;

namespace Volt.Tests;

public class DriveNamesTests
{
    private static readonly Dictionary<int, string> Windows = new() { [0] = "WDC WD30EZRX", [1] = "Samsung SSD 850 EVO 500GB", [2] = "CT4000BX500SSD1", [3] = "WD_BLACK SN850X 2000GB" };

    /// <summary>As reported for LibreHardwareMonitor 0.9.6 (#2520): three different SATA drives under one name.</summary>
    [Fact]
    public void Drives_under_a_wrong_name_get_their_own()
    {
        var better = DriveNames.Corrected([(0, "CT4000BX500SSD1"), (1, "CT4000BX500SSD1"), (2, "CT4000BX500SSD1"), (3, "WD_BLACK SN850X 2000GB")], () => Windows);
        Assert.Equal(new Dictionary<int, string> { [0] = "WDC WD30EZRX", [1] = "Samsung SSD 850 EVO 500GB" }, better);
    }

    [Fact]
    public void Two_equal_drives_stay_equal() =>
        Assert.Empty(DriveNames.Corrected([(4, "ST4000DM000"), (5, "ST4000DM000 ")], () => new Dictionary<int, string> { [4] = "ST4000DM000", [5] = "ST4000DM000" }));

    [Fact]
    public void Windows_is_not_asked_without_need()
    {
        static Dictionary<int, string> Never() => throw new InvalidOperationException("asked");
        Assert.Empty(DriveNames.Corrected([(0, "A"), (1, "B")], Never));
        Assert.Empty(DriveNames.Corrected([(0, "A"), (0, "A")], Never)); // numbers that cannot be right
        Assert.Empty(DriveNames.Corrected([(-1, "A"), (-1, "A")], Never));
    }

    [Fact]
    public void What_windows_does_not_know_stays() => Assert.Empty(DriveNames.Corrected([(7, "A"), (8, "A")], () => Windows));

    [Fact]
    public void Asking_windows_never_fails() => Assert.NotNull(DriveNames.OfWindows());
}
