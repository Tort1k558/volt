using Volt.Core.Analysis;
using Volt.Core.Testing;

namespace Volt.Tests;

public class DriverDiffTests
{
    [Fact]
    public void Changed_added_and_removed_drivers_are_reported_between_sessions()
    {
        var a = DemoData.Create(hot: true, durationSeconds: 60);
        var b = DemoData.Create(hot: false, durationSeconds: 60);
        a.Info.Snapshot!.Drivers = ["Audio|Realtek|6.0.1", "GPU|AMD|32.0.1", "Old|X|1.0"];
        b.Info.Snapshot!.Drivers = ["Audio|Realtek|6.0.1", "GPU|AMD|32.0.2", "New|Y|2.0"];
        var keys = SessionComparer.Compare(a, TimeRange.Whole(a), b, TimeRange.Whole(b)).Warnings.ToList();
        Assert.Contains(keys, w => w.Key == "compare.warn.driverChanged" && w.A == "GPU: 32.0.1" && w.B == "32.0.2");
        Assert.Contains(keys, w => w.Key == "compare.warn.driverAdded" && w.A == "New");
        Assert.Contains(keys, w => w.Key == "compare.warn.driverRemoved" && w.A == "Old");
        Assert.DoesNotContain(keys, w => w.A.StartsWith("Audio", StringComparison.Ordinal));
    }
}
