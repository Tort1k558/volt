namespace Volt.Core.Sampling;

/// <summary>
/// Threads of tests that no longer answer. They cannot be ended from outside, and they may still hold memory or the graphics card: a new
/// test on top of them would measure both at once. So nobody starts one while there are any.
/// </summary>
public static class LostWorkers
{
    private static readonly List<Thread> All = [];

    public static void Add(Thread thread) { lock (All) All.Add(thread); }

    /// <summary>One that came back after all no longer counts.</summary>
    public static bool Any { get { lock (All) { All.RemoveAll(t => !t.IsAlive); return All.Count > 0; } } }
}
