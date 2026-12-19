using System.Net.NetworkInformation;
using Volt.Core.Model;
using Volt.Core.Sampling;

namespace Volt.Windows.Sources;

/// <summary>
/// Optional network quality: ICMP round-trip time, jitter and packet loss to one host chosen by the user.
/// Off unless a host is set — it is the only Volt feature that sends anything over the network.
/// </summary>
public sealed class NetworkSource : ISensorSource
{
    public const string DeviceKey = "network";
    public const string SourceName = "Ping";
    private readonly Func<string> _host;
    private readonly Queue<bool> _recent = new();
    private Task<PingReply?>? _pending;
    private double _lastRtt = double.NaN;

    public NetworkSource(Func<string> host) => _host = host;

    public string Name => SourceName;
    public SourceStatus Status => new(Name, SourceHealth.Ok, "source.network");
    public IReadOnlyList<DeviceInfo> Devices { get; } = [new DeviceInfo(DeviceKey, DeviceKind.Network, "Network")];
    public IReadOnlyList<MetricInfo> Metrics { get; } =
    [
        new("network/ping", DeviceKey, "Ping", MetricKind.Other, Units.Milliseconds, SourceName, MetricRole.PingMs),
        new("network/jitter", DeviceKey, "Jitter", MetricKind.Other, Units.Milliseconds, SourceName),
        new("network/loss", DeviceKey, "Packet loss (last 30)", MetricKind.Load, Units.Percent, SourceName, MetricRole.PacketLoss),
    ];

    public void Open() { }

    public void Poll(long tick, ReadingSink sink)
    {
        string host = _host();
        if (string.IsNullOrWhiteSpace(host)) return;

        // The previous ping had a whole period to complete; collect it, then send the next one.
        if (_pending is { IsCompleted: true } done)
        {
            var reply = done.IsCompletedSuccessfully ? done.Result : null;
            bool ok = reply?.Status == IPStatus.Success;
            _recent.Enqueue(ok);
            while (_recent.Count > 30) _recent.Dequeue();
            if (ok)
            {
                double rtt = reply!.RoundtripTime;
                sink.Add(0, rtt);
                if (!double.IsNaN(_lastRtt)) sink.Add(1, Math.Abs(rtt - _lastRtt));
                _lastRtt = rtt;
            }
            else
            {
                sink.Add(0, SampleStatus.ReadError);
                _lastRtt = double.NaN;
            }
            sink.Add(2, 100.0 * _recent.Count(r => !r) / _recent.Count);
            _pending = null;
        }
        if (_pending is null)
        {
            var ping = new Ping();
            _pending = ping.SendPingAsync(host, 900).ContinueWith(t => { ping.Dispose(); return t.IsCompletedSuccessfully ? t.Result : null; });
        }
    }

    public void Dispose() { }
}
