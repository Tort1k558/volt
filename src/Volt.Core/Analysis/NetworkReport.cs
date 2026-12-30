namespace Volt.Core.Analysis;

/// <summary>Answers of one place on the way, in milliseconds.</summary>
public sealed record NetworkPath(int Sent, int Lost, double Median, double P95, double Worst)
{
    public bool Answers => Sent > Lost;
    /// <summary>Lost packets or answers that come much later than usual: both are felt as jumps in a game.</summary>
    public bool Unsteady => Answers && (Lost >= 2 && Lost >= Sent * 0.02 || P95 - Median > 30);

    public static NetworkPath Of(IEnumerable<double> answers, int sent)
    {
        var a = answers.Order().ToArray();
        return a.Length == 0 ? new(sent, sent, double.NaN, double.NaN, double.NaN) : new(sent, sent - a.Length, a[a.Length / 2], a[(int)(a.Length * 0.95)], a[^1]);
    }
}

/// <param name="Connected">There is a network card with a way out.</param>
/// <param name="Router">The first device on the way, usually at home.</param>
/// <param name="Outside">A large address on the internet, measured around any tunnel.</param>
/// <param name="Tunnel">Name of the VPN everything goes through, or "".</param>
/// <param name="ThroughTunnel">Answer time of an encrypted request through it (ms), NaN when unknown. A plain ping would be answered by the tunnel itself.</param>
/// <param name="NameMs">Time to look up a name, NaN when nobody answered.</param>
/// <param name="Program">Program with most of the traffic, "" when unknown (needs administrator rights).</param>
public sealed record NetworkState(bool Connected, bool Wireless, NetworkPath Router, NetworkPath Outside, string Tunnel, double ThroughTunnel, double NameMs, double DownMbit, double UpMbit, string Program)
{
    /// <summary>Speed of the cable connection and the most its card can do (Mbit/s); 0 when unknown or wireless.</summary>
    public double LinkMbit { get; init; }
    public double CardMbit { get; init; }
    /// <summary>Somebody has fixed the speed by hand.</summary>
    public bool LinkFixed { get; init; }
    /// <summary>"host:port" of the proxy Windows sends browsers to although nobody answers there; "" when all is well.</summary>
    public string DeadProxy { get; init; } = "";
    /// <summary>That address is this PC itself.</summary>
    public bool ProxyHere { get; init; }
    /// <summary>Somebody else answered in place of a page of Microsoft: the network wants a sign-in or a payment first.</summary>
    public bool Portal { get; init; }
    /// <summary>A connection to a large server was accepted, whatever pings say. Not asked through a tunnel, which may accept it itself.</summary>
    public bool Reaches { get; init; }
    /// <summary>The name server of this PC, and whether others look up names at the same time.</summary>
    public string NameServer { get; init; } = "";
    public bool NamesElsewhere { get; init; }
    /// <summary>This PC has an address of the newer kind, and nothing can be reached with it.</summary>
    public bool DeadSix { get; init; }
}

/// <param name="Key">offline, portal, dnsDead, tunnelDead, ipv6, noRouter, noInternet, proxyHere, proxyAway, homeWifi, homeCable, busy, provider, tunnel, dns, slowCable, slowSet, far, unknown or fine.</param>
public sealed record NetworkVerdict(string Key);

/// <summary>Names the first part of the way where the delay begins: at home, own traffic, the provider or a VPN.</summary>
public static class NetworkReport
{
    public const double TunnelCost = 30, SlowNames = 500, Far = 100;
    /// <summary>Enough traffic to fill an ordinary line; sending fills it much earlier.</summary>
    public const double MuchDown = 20, MuchUp = 5;

    public static NetworkVerdict Judge(NetworkState s)
    {
        if (!s.Connected) return new("offline");
        if (s.Portal) return new("portal");
        // Certain only because somebody else did answer: then the line is good and one server is not.
        bool names = double.IsFinite(s.NameMs), dead = !names && s.NamesElsewhere && s.Tunnel.Length == 0;
        string proxy = s.DeadProxy.Length == 0 ? "" : s.ProxyHere ? "proxyHere" : "proxyAway";
        if (!s.Outside.Answers)
        {
            // Some networks swallow pings although everything works. Names prove that only without a tunnel, which may answer them itself.
            if (double.IsFinite(s.ThroughTunnel) || s.Tunnel.Length == 0 && (names || dead || s.Reaches))
                return new(dead ? "dnsDead" : proxy.Length > 0 ? proxy : !names && s.Tunnel.Length == 0 ? "dns" : s.DeadSix ? "ipv6" : "unknown");
            return new(s.Router.Answers ? "noInternet" : "noRouter");
        }
        // The line works and no page opens: worse than any delay, and no ping shows it.
        if (dead) return new("dnsDead");
        if (s.Tunnel.Length > 0 && !names && !double.IsFinite(s.ThroughTunnel)) return new("tunnelDead");
        if (proxy.Length > 0) return new(proxy);
        if (s.Outside.Unsteady)
            // Many routers answer pings late although they pass everything on at once. Only together with a bad way outside it counts.
            return new(s.Router.Unsteady ? s.Wireless ? "homeWifi" : "homeCable" : s.DownMbit >= MuchDown || s.UpMbit >= MuchUp ? "busy" : "provider");
        if (s.Tunnel.Length > 0 && s.ThroughTunnel - s.Outside.Median >= TunnelCost) return new("tunnel");
        if (!double.IsFinite(s.NameMs) || s.NameMs > SlowNames) return new("dns");
        if (s.DeadSix) return new("ipv6");
        // Pings are small and quick on such a cable; only downloads show it, and nobody thinks of the cable.
        if (!s.Wireless && s.LinkMbit is > 0 and <= 100 && s.CardMbit >= 1000) return new(s.LinkFixed ? "slowSet" : "slowCable");
        return new(s.Outside.Median > Far ? "far" : "fine");
    }
}
