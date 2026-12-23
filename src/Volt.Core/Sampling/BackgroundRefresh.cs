using System.Diagnostics;

namespace Volt.Core.Sampling;

/// <summary>
/// Reads a device that may take seconds to answer, such as a hard drive, on a thread of its own, so that all other sensors
/// keep their rhythm. Readings never overlap: a request during a reading is dropped.
/// </summary>
public sealed class BackgroundRefresh : IDisposable
{
    private readonly Action _work;
    private readonly AutoResetEvent _go = new(false);
    private readonly ManualResetEventSlim _idle = new(true);
    private readonly Thread _thread;
    private volatile bool _stop;
    private long _started;
    private int _completed;

    public BackgroundRefresh(string name, Action work)
    {
        _work = work;
        _thread = new Thread(Run) { IsBackground = true, Name = name };
        _thread.Start();
    }

    /// <summary>Number of finished readings, failed ones included.</summary>
    public int Completed => Volatile.Read(ref _completed);

    /// <summary>How long the present reading has been running; zero when the values are up to date.</summary>
    public TimeSpan Overdue => _idle.IsSet ? TimeSpan.Zero : Stopwatch.GetElapsedTime(Interlocked.Read(ref _started));

    /// <summary>Starts a reading and waits for it, but no longer than <paramref name="patience"/>.</summary>
    /// <returns>True when nothing is outstanding any more.</returns>
    public bool Request(TimeSpan patience)
    {
        if (_stop) return false;
        if (_idle.IsSet)
        {
            Interlocked.Exchange(ref _started, Stopwatch.GetTimestamp());
            _idle.Reset();
            _go.Set();
        }
        return _idle.Wait(patience);
    }

    private void Run()
    {
        while (true)
        {
            _go.WaitOne();
            if (_stop) return;
            try { _work(); } catch (Exception) { /* the owner sees old or missing values */ }
            Interlocked.Increment(ref _completed);
            _idle.Set();
        }
    }

    /// <summary>Waits a few seconds for a running reading, because its device is about to be closed.</summary>
    public void Dispose()
    {
        if (_stop) return;
        _stop = true;
        _go.Set();
        _thread.Join(TimeSpan.FromSeconds(5));
    }
}
