using Volt.Core.Model;
using Volt.Storage;
using static Volt.Tests.TestData;

namespace Volt.Tests;

public class RetentionTests
{
    [Fact]
    public void Old_sessions_are_selected_and_compaction_keeps_data()
    {
        using var dir = new TempDir();
        using var db = VoltDatabase.Open(dir.Path);
        long old = db.CreateSession(new SessionInfo { Name = "old", StartedUtc = DateTime.UtcNow.AddDays(-100), PeriodMs = 1000, Status = SessionStatus.Completed }, [Cpu], [Load()]);
        long fresh = db.CreateSession(new SessionInfo { Name = "new", StartedUtc = DateTime.UtcNow.AddDays(-1), PeriodMs = 1000, Status = SessionStatus.Completed }, [Cpu], [Load()]);
        long bg = db.CreateSession(new SessionInfo { Name = "bg", StartedUtc = DateTime.UtcNow.AddDays(-200), PeriodMs = 1000, Status = SessionStatus.Recording }, [Cpu], [Load()], VoltDatabase.KindBackground);
        Assert.Equal([old], db.SessionsOlderThan(DateTime.UtcNow.AddDays(-30)));
        db.DeleteSession(old);
        db.Compact();
        Assert.Single(db.ListSessions());
        Assert.Equal(fresh, db.ListSessions()[0].Id);
        Assert.NotEqual(0, bg);
    }
}
