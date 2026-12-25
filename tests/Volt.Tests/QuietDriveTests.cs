using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Storage;
using Volt.Windows.Sources;

namespace Volt.Tests;

public class QuietDriveTests
{
    /// <summary>Fails when a new version of the library has renamed what Volt calls; Volt would silently go back to opening volumes.</summary>
    [Fact]
    public void The_library_still_has_the_parts_volt_calls() => Assert.True(QuietDrive.Possible);

    /// <summary>With the drives of the PC that runs the tests; without administrator rights there are none.</summary>
    [Fact]
    public void It_tells_the_same_as_the_library_itself()
    {
        var computer = new Computer { IsStorageEnabled = true };
        try
        {
            computer.Open();
            foreach (var drive in computer.Hardware.OfType<StorageDevice>())
            {
                drive.Update();
                var before = drive.Sensors.Where(s => s.Value is not null && s.SensorType is SensorType.Temperature or SensorType.Level or SensorType.Data).ToDictionary(s => s.Identifier.ToString(), s => s.Value!.Value);
                Assert.True(QuietDrive.Update(drive));
                foreach (var s in drive.Sensors.Where(s => before.ContainsKey(s.Identifier.ToString())))
                    Assert.InRange(s.Value ?? float.NaN, before[s.Identifier.ToString()] - 5, before[s.Identifier.ToString()] + 5);
            }
        }
        finally { computer.Close(); }
    }
}
