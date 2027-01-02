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
    /// <summary>Not connected, and this network card is switched off in Windows; "" when none is.</summary>
    public string CardOff { get; init; } = "";
    /// <summary>The cable or the Wi-Fi is connected, but the PC has no address that leads anywhere.</summary>
    public bool NoAddress { get; init; }
    /// <summary>Somebody has entered the address by hand.</summary>
    public bool ByHand { get; init; }
    /// <summary>How far the clock of this PC is ahead of the internet; null when unknown.</summary>
    public TimeSpan? ClockOff { get; init; }
    /// <summary>Whether any page arrived from Microsoft; null = not asked. Through a tunnel it takes the same way as everything else.</summary>
    public bool? Page { get; init; }
    /// <summary>The page came through the proxy that Windows has set. In a company that may be the only way out, and nothing else has to work.</summary>
    public bool Proxied { get; init; }
    /// <summary>Sites the hosts file of this PC leads elsewhere, and programs the firewall of Windows keeps offline.</summary>
    public IReadOnlyList<string> Hosts { get; init; } = [];
    public IReadOnlyList<string> Blocked { get; init; } = [];
}

/// <param name="Key">offline, cardOff, noAddress, addressSet, clock, maybeBusy, somewhere, portal, dnsDead, tunnelDead, ipv6, noRouter, noInternet, tunnelBlocks, namesOnly, proxyHere, proxyAway, homeWifi, homeCable, busy, provider, tunnel, dns, slowCable, slowSet, far, unknown or fine.</param>
public sealed record NetworkVerdict(string Key);

/// <summary>Names the first part of the way where the delay begins: at home, own traffic, the provider or a VPN.</summary>
public static class NetworkReport
{
    public const double TunnelCost = 30, SlowNames = 500, Far = 100;
    /// <summary>Enough traffic to fill an ordinary line; sending fills it much earlier.</summary>
    public const double MuchDown = 20, MuchUp = 5;
    /// <summary>Enough to fill a slow line (ADSL, mobile), but nobody knows whether this is one.</summary>
    public const double SomeDown = 5, SomeUp = 1.5;
    /// <summary>From here on certificates of sites are refused as not yet or no longer valid.</summary>
    private static readonly TimeSpan WrongClock = TimeSpan.FromDays(1);

    public static NetworkVerdict Judge(NetworkState s)
    {
        if (!s.Connected) return new(s.NoAddress ? s.ByHand ? "addressSet" : "noAddress" : s.CardOff.Length > 0 ? "cardOff" : "offline");
        // Whoever goes around the proxy of a company is shown a page of its firewall; browsers do not see it.
        if (s.Portal && !s.Proxied) return new("portal");
        // Before everything that is asked encrypted: with a wrong date those answers are refused on this very PC.
        if (s.ClockOff is { } off && off.Duration() >= WrongClock) return new("clock");
        // Certain only because somebody else did answer: then the line is good and one server is not.
        bool names = double.IsFinite(s.NameMs), dead = !names && s.NamesElsewhere && s.Tunnel.Length == 0;
        string proxy = s.DeadProxy.Length == 0 ? "" : s.ProxyHere ? "proxyHere" : "proxyAway";
        if (!s.Outside.Answers)
        {
            if (s.Proxied) return new("unknown");
            // Only names are answered. They are as well where a firewall on this PC or an unpaid bill stops everything else.
            if (names && !s.Reaches && s.Page == false && s.Tunnel.Length == 0 && proxy.Length == 0) return new("namesOnly");
            // Some networks swallow pings although everything works. Names prove that only without a tunnel, which may answer them itself.
            if (double.IsFinite(s.ThroughTunnel) || s.Tunnel.Length == 0 && (names || dead || s.Reaches))
                return new(dead ? "dnsDead" : proxy.Length > 0 ? proxy : !names && s.Tunnel.Length == 0 ? "dns" : s.DeadSix ? "ipv6" : "unknown");
            // Many VPNs let nothing pass beside themselves, not even to the router. As long as one is on nobody can tell where it ends.
            if (s.Tunnel.Length > 0) return new("tunnelBlocks");
            return new(s.Router.Answers ? "noInternet" : s.ByHand ? "addressSet" : "noRouter");
        }
        // The line works and no page opens: worse than any delay, and no ping shows it.
        if (dead) return new("dnsDead");
        // Names may still be answered by the router at home, beside the tunnel. That no page comes either settles it.
        if (s.Tunnel.Length > 0 && !double.IsFinite(s.ThroughTunnel) && (!names || s.Page == false)) return new("tunnelDead");
        if (proxy.Length > 0) return new(proxy);
        bool much = s.DownMbit >= MuchDown || s.UpMbit >= MuchUp, some = s.DownMbit >= SomeDown || s.UpMbit >= SomeUp;
        if (s.Outside.Unsteady)
        {
            // Own traffic first, also when the way to the router is late: a full Wi-Fi looks like a bad one, and a pause tells them apart.
            if (much) return new("busy");
            // Many routers answer pings late although they pass everything on at once. Only together with a bad way outside it counts.
            if (s.Router.Unsteady) return new(s.Wireless ? "homeWifi" : "homeCable");
            return new(some ? "maybeBusy" : s.Router.Answers ? "provider" : "somewhere");
        }
        // A line that is full all the time is late all the time, and evenly.
        if (much && s.Outside.Median > Far) return new("busy");
        if (s.Tunnel.Length > 0 && s.ThroughTunnel - s.Outside.Median >= TunnelCost) return new("tunnel");
        if ((!names || s.NameMs > SlowNames) && !s.Proxied) return new("dns"); // the proxy looks names up by itself
        if (s.DeadSix) return new("ipv6");
        // Pings are small and quick on such a cable; only downloads show it, and nobody thinks of the cable.
        if (!s.Wireless && s.LinkMbit is > 0 and <= 100 && s.CardMbit >= 1000) return new(s.LinkFixed ? "slowSet" : "slowCable");
        return new(s.Outside.Median > Far ? "far" : "fine");
    }
}
