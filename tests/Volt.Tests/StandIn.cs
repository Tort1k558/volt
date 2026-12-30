using Volt.Windows.Frames;

namespace Volt.Tests;

/// <summary>
/// A script in place of PresentMon. It starts no program to look at its arguments: on a loaded server each "find" took a second, and with
/// time running faster in these tests a stand-in that wanted to speak was taken for a silent one.
/// </summary>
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

    public PresentMonCapture Capture(double speed) => new() { Find = () => _script, SecondsPerSecond = speed };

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
        for (int i = 0; i < 20; i++) try { _dir.Dispose(); return; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Thread.Sleep(100); }
    }
}
