using Volt.Core.Analysis;

namespace Volt.Desktop.Services;

/// <summary>
/// Collects the frames between two presses of a key. The recording goes on untouched; this only answers at once, while the game
/// still runs. All times are QueryPerformanceCounter milliseconds. Frames come from the thread that reads PresentMon.
/// </summary>
public sealed class RunMeter
{
    private readonly object _lock = new();
    private readonly List<double> _frames = [];
    private double _from = double.NaN, _to = double.NaN;
    private bool _settled;
    private double _last = double.NaN;

    public bool Running { get { lock (_lock) return !double.IsNaN(_from) && double.IsNaN(_to); } }
    /// <summary>PresentMon tells of a frame a second or more after it was shown; one from after the end means that all have arrived.</summary>
    public bool Settled { get { lock (_lock) return _settled; } }

    public double Elapsed(double nowMs) { lock (_lock) return double.IsNaN(_from) ? 0 : Math.Max(0, nowMs - _from); }

    /// <returns>False while the frames of the run before are still arriving.</returns>
    public bool Begin(double nowMs)
    {
        lock (_lock)
        {
            if (!double.IsNaN(_from)) return false;
            Clear();
            _from = nowMs;
            return true;
        }
    }

    /// <summary>Null when it was too short to mean anything; then it is as if it had never begun.</summary>
    public (double FromMs, double ToMs)? End(double nowMs)
    {
        lock (_lock)
        {
            if (double.IsNaN(_from) || !double.IsNaN(_to)) return null;
            if (nowMs - _from < MeasuredRuns.LeastMs) { Clear(); return null; }
            _to = nowMs;
            return (_from, _to);
        }
    }

    /// <summary>The game or the recording ends before the second press: the run ends with its last frame. Null when that is too short.</summary>
    public (double FromMs, double ToMs)? EndWithLastFrame()
    {
        double last;
        lock (_lock) last = _last;
        if (!double.IsNaN(last)) return End(last);
        Reset();
        return null;
    }

    public void Frame(double atMs, double frameMs)
    {
        lock (_lock)
        {
            if (double.IsNaN(_from) || atMs < _from) return;
            if (atMs > _to) _settled = true;
            else { _frames.Add(frameMs); _last = atMs + frameMs; }
        }
    }

    /// <summary>The result of the run that has ended; the next one can begin.</summary>
    public FrameStatistics Take()
    {
        lock (_lock)
        {
            var stats = FrameStats.Compute(_frames);
            Clear();
            return stats;
        }
    }

    public void Reset() { lock (_lock) Clear(); }

    private void Clear()
    {
        _frames.Clear();
        (_from, _to, _last, _settled) = (double.NaN, double.NaN, double.NaN, false);
    }
}
