using Volt.Storage;

namespace Volt.Tests;

public class DatabaseRecoveryTests
{
    [Fact]
    public void Damaged_file_is_kept_and_a_new_database_is_created()
    {
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, VoltDatabase.FileName), "not a database");
        using (var db = VoltDatabase.OpenOrRecover(dir.Path, out var moved))
        {
            Assert.NotNull(moved);
            Assert.Equal("not a database", File.ReadAllText(moved!));
            Assert.Empty(db.ListSessions());
        }
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        using var again = VoltDatabase.OpenOrRecover(dir.Path, out var none);
        Assert.Null(none);
    }
}
