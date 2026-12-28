using System.IO;
using Microsoft.Data.Sqlite;
using Volt.Storage;

namespace Volt.Tests;

public class LockedFolderTests
{
    /// <summary>Volt did not start at all from a folder that it may not write to.</summary>
    [Fact]
    public void A_folder_that_cannot_be_written_is_told_from_a_damaged_database()
    {
        string blocked = Path.Combine(Path.GetTempPath(), "volt-locked-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(blocked, "a file where the folder should be");
        try { Assert.True(VoltDatabase.CannotWrite(Assert.ThrowsAny<Exception>(() => VoltDatabase.OpenOrRecover(blocked, out _)))); }
        finally { File.Delete(blocked); }
        Assert.True(VoltDatabase.CannotWrite(new SqliteException("", 8)));
        Assert.True(VoltDatabase.CannotWrite(new SqliteException("", 14)));
        Assert.False(VoltDatabase.CannotWrite(new SqliteException("", 11)));
        Assert.False(VoltDatabase.CannotWrite(new InvalidOperationException()));
        using var db = VoltDatabase.OpenWithoutSaving(blocked);
        Assert.True(db.InMemory && db.FolderLocked);
        Assert.False(File.Exists(blocked) || Directory.Exists(blocked));
    }
}
