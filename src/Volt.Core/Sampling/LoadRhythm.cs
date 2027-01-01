using System.Diagnostics;

namespace Volt.Core.Sampling;

/// <summary>
/// When to load and when to rest, the same for processor and graphics card, so that both begin in the same moment. A steady load is
/// easy for a power supply; the jump from rest to everything at once is what makes a PC go off in games.
/// </summary>
public static class LoadRhythm
{
    /// <summary>Seconds of load and of rest, in turn. Uneven, because games are not regular either.</summary>
    private static readonly double[] Phases = [3, 1, 0.5, 0.5, 0.5, 0.5, 1.5, 0.5];
    public static readonly double Cycle = Phases.Sum();
    /// <summary>Part of the time under load.</summary>
    public static readonly double Share = Phases.Where((_, i) => i % 2 == 0).Sum() / Cycle;

    /// <param name="seconds">On any clock that both sides share.</param>
    /// <returns>Whether to load now, and how long this phase still lasts.</returns>
    public static (bool Load, double Left) At(double seconds)
    {
        double at = seconds % Cycle;
        for (int i = 0; i < Phases.Length; i++)
        {
            if (at < Phases[i]) return (i % 2 == 0, Phases[i] - at);
            at -= Phases[i];
        }
        return (true, 0);
    }

    /// <summary>Returns at once under load, otherwise when the rest is over or the test ends.</summary>
    public static void Wait(CancellationToken token)
    {
        while (!token.IsCancellationRequested && At(Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency) is (false, var left)) token.WaitHandle.WaitOne((int)Math.Ceiling(left * 1000));
    }

    /// <summary>Jumps from rest to full load in this time.</summary>
    public static int JumpsIn(TimeSpan time) => (int)(time.TotalSeconds / Cycle * Phases.Length / 2);
}
