namespace Volt.Core.Analysis;

/// <summary>
/// Recognises a frame-rate cap inside the game. PresentMon counts everything between two frames as processor work, also the
/// time a game sleeps to keep its own limit: such a game looks exactly like one that needs a faster processor
/// (measured with tools/dev/cap-test.ps1: 16.4 of 16.7 ms "busy" with 35 % of one thread used).
/// </summary>
public static class FrameCap
{
    /// <summary>A game that is held back by the processor keeps at least one thread busy; percent of one logical processor.</summary>
    public const double BusyThread = 60;
    /// <summary>Real work varies from frame to frame; a cap that waits in a loop does not.</summary>
    public const double SteadyShare = 0.7, SteadyWithin = 0.04;

    /// <summary>True when the processor side cannot be taken at its word.</summary>
    public static bool Held(IReadOnlyList<FrameTiming> frames, IReadOnlyList<ActivitySample> activity)
    {
        var threads = activity.Select(a => a.GameThread).Where(double.IsFinite).Order().ToArray();
        return threads.Length >= 10 && threads[threads.Length / 2] < BusyThread || Steady(frames);
    }

    /// <summary>Whether nearly all frames took the same time, as with V-Sync or a limit.</summary>
    public static bool Steady(IReadOnlyList<FrameTiming> frames)
    {
        var times = FrameStats.Ascending(frames, f => f.FrameMs, f => f > 0);
        if (times.Length < 100) return false;
        double median = times[times.Length / 2];
        return times.Count(x => Math.Abs(x - median) <= median * SteadyWithin) >= times.Length * SteadyShare;
    }
}
