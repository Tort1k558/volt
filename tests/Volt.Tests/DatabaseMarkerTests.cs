using Volt.Storage;

namespace Volt.Tests;

public class DatabaseMarkerTests
{
    [Fact]
    public void Marker_exists_while_open_and_is_removed_on_clean_close()
    {
        using var dir = new TempDir();
        string marker = Path.Combine(dir.Path, VoltDatabase.RunningMarker);
        var db = VoltDatabase.OpenOrRecover(dir.Path, out _);
        Assert.True(File.Exists(marker));
        db.Dispose();
        Assert.False(File.Exists(marker));
        // A leftover marker (crash) triggers the page check; a healthy database still opens normally.
        File.WriteAllText(marker, "1");
        using var again = VoltDatabase.OpenOrRecover(dir.Path, out var moved);
        Assert.Null(moved);
    }
}
