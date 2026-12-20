using Volt.Core.Model;
using Volt.Storage;
using static Volt.Tests.TestData;

namespace Volt.Tests;

public class FrameStatsCacheTests
{
    [Fact]
    public void Cache_is_used_and_refreshed_when_frames_are_added()
    {
        using var dir = new TempDir();
        using var db = VoltDatabase.Open(dir.Path);
        long id = db.CreateSession(new SessionInfo { Name = "g", StartedUtc = DateTime.UtcNow, PeriodMs = 1000, Status = SessionStatus.Completed }, [Cpu], [Load()]);
        Assert.Null(db.FrameStatsCached(id));
        db.AppendPresentFrames(id, Enumerable.Range(0, 1000).Select(i => new VoltDatabase.PresentRow(i * 10.0, 10, 8, 16)).ToList());
        var a = db.FrameStatsCached(id)!.Value;
        Assert.Equal(100, a.AverageFps, 1);
        Assert.Equal(a, db.FrameStatsCached(id));
        db.AppendPresentFrames(id, Enumerable.Range(1000, 1000).Select(i => new VoltDatabase.PresentRow(i * 10.0, 20, 8, 16)).ToList());
        var b = db.FrameStatsCached(id)!.Value;
        Assert.Equal(2000, b.Frames);
        Assert.True(b.AverageFps < a.AverageFps);
        db.DeleteSession(id);
        Assert.Null(db.FrameStatsCached(id));
    }
}
