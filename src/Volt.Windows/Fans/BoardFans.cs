using LibreHardwareMonitor.Hardware;
using Volt.Core.Analysis;

namespace Volt.Windows.Fans;

/// <summary>A fan of the motherboard that has a speed sensor and can be set.</summary>
public sealed class BoardFan
{
    private readonly ISensor _speed;
    private readonly IControl _control;
    internal BoardFan(ISensor speed, IControl control) { _speed = speed; _control = control; }

    public string Name => _speed.Name;
    /// <summary>Updated by the normal sensor polling.</summary>
    public double Rpm => _speed.Value is { } v && float.IsFinite(v) ? v : double.NaN;
    internal void Set(int percent) => _control.SetSoftware(percent);
    internal void Release() => _control.SetDefault();
}

/// <summary>Real fans and a real microphone for the noise measurement.</summary>
public sealed class BoardFanRig(IReadOnlyList<BoardFan> fans, int microphone, Func<double> temperature) : IFanRig
{
    private readonly HashSet<int> _changed = [];

    public void Set(int fan, int percent)
    {
        lock (_changed) _changed.Add(fan);
        fans[fan].Set(Math.Clamp(percent, FanNoiseSweep.Lowest, 100));
    }

    public void Restore()
    {
        lock (_changed)
        {
            foreach (int fan in _changed) fans[fan].Release();
            _changed.Clear();
        }
    }

    public double Rpm(int fan) => fans[fan].Rpm;
    public double Temperature() => temperature();
    public NoiseReading Listen(TimeSpan time, CancellationToken token) => NoiseAnalyzer.Analyze(Microphone.Record(microphone, time, token), Microphone.Rate);
    public void Wait(TimeSpan time, CancellationToken token) { if (token.WaitHandle.WaitOne(time)) token.ThrowIfCancellationRequested(); }
}
