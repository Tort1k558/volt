using Volt.Core.Model;

namespace Volt.Core.Analysis;

/// <summary>
/// Which graphics card counts when there are several. Most laptops have one inside the processor and a fast one for games;
/// the first in the list is usually the wrong one.
/// </summary>
public static class MainGpu
{
    public static bool IsGpuRole(MetricRole role) => role is >= MetricRole.GpuLoad and <= MetricRole.GpuFrequency;

    /// <summary>
    /// Now: the card with the most memory of its own that delivers values. If it has nothing to do while another one works,
    /// that one. Null when no card delivers anything.
    /// </summary>
    /// <param name="value">Present value of a metric by index; null when there is none.</param>
    public static string? Now(IReadOnlyList<MetricInfo> metrics, Func<int, double?> value)
    {
        var cards = new Dictionary<string, (double Load, double Memory, int Order)>();
        for (int i = 0; i < metrics.Count; i++)
        {
            if (!IsGpuRole(metrics[i].Role) || value(i) is not { } v) continue;
            var card = cards.GetValueOrDefault(metrics[i].DeviceKey, (-1, 0, cards.Count));
            if (metrics[i].Role == MetricRole.GpuLoad) card.Load = v;
            else if (metrics[i].Role == MetricRole.GpuMemoryTotal) card.Memory = v;
            cards[metrics[i].DeviceKey] = card;
        }
        if (cards.Count == 0) return null;
        var large = cards.OrderByDescending(c => c.Value.Memory).ThenBy(c => c.Value.Order).First();
        var busy = cards.OrderByDescending(c => c.Value.Load).ThenBy(c => c.Value.Order).First();
        return large.Value.Load < 5 && busy.Value.Load >= 30 ? busy.Key : large.Key;
    }

    /// <summary>In a recording: the card that had the most to do, because that is where the game ran.</summary>
    public static string? Of(IReadOnlyList<Series> series)
    {
        string? best = null;
        double most = -1;
        foreach (var s in series)
        {
            if (s.Metric.Role != MetricRole.GpuLoad) continue;
            double sum = 0;
            int n = 0;
            for (int i = 0; i < s.Count; i++) if (s.S[i] == SampleStatus.Ok && double.IsFinite(s.V[i])) { sum += s.V[i]; n++; }
            if (n > 0 && sum / n > most) (most, best) = (sum / n, s.Metric.DeviceKey);
        }
        return best;
    }
}
