using Volt.Windows.Frames;

namespace Volt.Tests;

/// <summary>
/// Time that passes only when a test says so. Then it does not matter how long a loaded server takes to start a stand-in, and half a
/// minute of silence costs nothing.
/// </summary>
internal sealed class HandClock : TimeProvider
{
    private sealed class Tick(HandClock clock, TimerCallback call, object? state, TimeSpan due, TimeSpan period) : ITimer
    {
        public TimeSpan Next = clock._now + due;
        public void Fire() { Next += period; call(state); }
        public bool Change(TimeSpan due, TimeSpan period) => throw new NotSupportedException();
        public void Dispose() => clock._ticks.Remove(this);
        public ValueTask DisposeAsync() { Dispose(); return default; }
    }

    private readonly List<Tick> _ticks = [];
    private TimeSpan _now = TimeSpan.FromHours(1);
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() { lock (_ticks) return _now.Ticks; }
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) { var t = new Tick(this, callback, state, dueTime, period); _ticks.Add(t); return t; }

    /// <summary>Second by second; what is due runs on this thread, so afterwards it has happened.</summary>
    public void Pass(int seconds)
    {
        for (int i = 0; i < seconds; i++)
        {
            lock (_ticks) _now += TimeSpan.FromSeconds(1);
            foreach (var t in _ticks.Where(t => t.Next <= _now).ToList()) t.Fire();
        }
    }
}

/// <summary>A script in place of PresentMon. It starts no program to look at its arguments: on a loaded server each "find" took a second.</summary>
internal sealed class StandIn : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly string _script;
    public string Starts => Path.Combine(_dir.Path, "starts.txt");
    public string File(string name) => Path.Combine(_dir.Path, name);

    /// <param name="body">What it does. "plain" is defined when it need not follow frames to the screen. Its arguments go into <see cref="Starts"/>.</param>
    public StandIn(string body)
    {
        _script = File("pm.cmd");
        System.IO.File.WriteAllText(_script, $"""
            @echo off
            set "args=%*"
            if not "%args:--terminate_existing_session=%"=="%args%" exit /b 0
            echo %*>>"{Starts}"
            set plain=
            if not "%args:--no_track_display=%"=="%args%" set plain=1
            {body}
            """.Replace("\r\n", "\n").Replace("\n", "\r\n"));
    }

    public PresentMonCapture Capture(HandClock clock) => new() { Find = () => _script, Clock = clock };

    /// <summary>The arguments of every start so far. The script may be writing at this moment; neither may lock the other out.</summary>
    public string[] Launches()
    {
        for (int i = 0; ; i++)
            try
            {
                if (!System.IO.File.Exists(Starts)) return [];
                using var file = new FileStream(Starts, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(file);
                return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            }
            catch (IOException) when (i < 50) { Thread.Sleep(100); }
    }

    /// <summary>Waits for something that has to happen, however long a loaded server takes.</summary>
    public static async Task Until(Func<bool> done, string what, double seconds = 120)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!done())
        {
            Assert.True(clock.Elapsed.TotalSeconds < seconds, what);
            await Task.Delay(50);
        }
    }

    public void Dispose()
    {
        // The script may live a moment longer than the capture that has ended it.
        for (int i = 0; i < 20 && Directory.Exists(_dir.Path); i++) { if (i > 0) Thread.Sleep(100); _dir.Dispose(); }
    }
}
