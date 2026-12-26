using System.IO;
using System.Text.Json;

namespace Volt.Tests;

public class SensorLibraryTests
{
    /// <summary>
    /// BlackSharp.Hardware before 1.0.5 wrote to the power chips of DDR5 modules when reading sensors and restarted PCs at once (Fan
    /// Control 290, December 2026). A newer LibreHardwareMonitor brings it along, so an update must not let it in unnoticed.
    /// </summary>
    [Fact]
    public void The_library_that_restarted_computers_is_not_used()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Volt.slnx"))) root = root.Parent;
        Assert.NotNull(root);
        var found = Directory.GetDirectories(Path.Combine(root.FullName, "src")).Select(d => Path.Combine(d, "packages.lock.json")).Where(File.Exists).SelectMany(Packages).ToList();
        Assert.Contains(found, p => p.Name == "LibreHardwareMonitorLib");
        Assert.DoesNotContain(found, p => Dangerous(p.Name, p.Version));
    }

    [Theory]
    [InlineData("BlackSharp.Hardware", "1.0.4", true)]
    [InlineData("BlackSharp.Hardware.Memory", "1.0.4-beta1", true)]
    [InlineData("BlackSharp.Hardware", "1.0.5", false)]
    [InlineData("BlackSharp.Core", "1.0.4", false)]
    [InlineData("RAMSPDToolkit-NDD", "1.4.2", false)]
    public void Which_versions_are_dangerous(string name, string version, bool expected) => Assert.Equal(expected, Dangerous(name, version));

    private static bool Dangerous(string name, string version) =>
        name.StartsWith("BlackSharp.Hardware", StringComparison.OrdinalIgnoreCase) && Version.Parse(version.Split('-', '+')[0]) < new Version(1, 0, 5);

    private static List<(string Name, string Version)> Packages(string file)
    {
        using var json = JsonDocument.Parse(File.ReadAllText(file));
        return json.RootElement.GetProperty("dependencies").EnumerateObject().SelectMany(f => f.Value.EnumerateObject())
            .Where(p => p.Value.TryGetProperty("resolved", out _)).Select(p => (p.Name, p.Value.GetProperty("resolved").GetString()!)).ToList();
    }
}
