using Volt.Core.Model;

namespace Volt.Core.Analysis;

/// <summary>
/// What a graphics card did over some time, in seconds. Single peaks prove nothing: every card touches its power limit for a moment, and
/// opening a window loads it fully for a second.
/// </summary>
/// <param name="Working">It had noticeable work.</param>
/// <param name="Full">Of that, it was fully busy.</param>
/// <param name="AtHeat">Of that, it was as hot as it may get.</param>
/// <param name="AtPower">Of that, it took all the power it may.</param>
public sealed record GpuCourse(double Working, double Full, double AtHeat, double AtPower)
{
    private const double Work = 30, Busy = 90, NearHeat = 2, NearPower = 0.95;
    /// <summary>Less work than this tells nothing about a card.</summary>
    public const double Enough = 60;
    private const double Lasting = 20;

    /// <summary>idle, heat, power, waits (it was seldom fully busy) or full.</summary>
    public string Verdict => Working < Enough ? "idle" : AtHeat >= Lasting && AtHeat >= Working * 0.05 ? "heat" : AtPower >= Working * 0.3 ? "power" : Full < Working * 0.3 ? "waits" : "full";

    /// <param name="heat">Highest temperature allowed; null when it is not known.</param>
    /// <param name="power">Most power allowed in watts; null when it is not known.</param>
    public static GpuCourse? Of(SessionData data, string card, double? heat, double? power)
    {
        Series? Find(MetricRole role) => data.Series.FirstOrDefault(s => s.Metric.Role == role && s.Metric.DeviceKey == card);
        if (Find(MetricRole.GpuLoad) is not { Count: > 1 } load) return null;
        var (temperature, watts) = (Find(MetricRole.GpuTemperature), Find(MetricRole.GpuPower));
        double working = 0, full = 0, hot = 0, limited = 0;
        for (int i = 1; i < load.Count; i++)
        {
            if (load.S[i] != SampleStatus.Ok || !(load.V[i] >= Work)) continue;
            double seconds = Math.Min(load.T[i] - load.T[i - 1], 5000) / 1000.0; // a gap, as in sleep, is no work
            working += seconds;
            if (load.V[i] >= Busy) full += seconds;
            if (At(temperature, load.T[i]) >= heat - NearHeat) hot += seconds;
            if (At(watts, load.T[i]) >= power * NearPower) limited += seconds;
        }
        return new(working, full, hot, limited);
    }

    /// <summary>The value known at that time, not older than five seconds.</summary>
    private static double? At(Series? s, long time)
    {
        if (s is null) return null;
        int i = Array.BinarySearch(s.T, time);
        if (i < 0) i = ~i - 1;
        return i >= 0 && time - s.T[i] <= 5000 && s.S[i] == SampleStatus.Ok ? s.V[i] : null;
    }
}
