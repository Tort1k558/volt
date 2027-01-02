using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Session;
using Microsoft.Win32;
using Volt.Core.Analysis;

namespace Volt.Windows.Network;

/// <summary>
/// Measures where a delay on the way to the internet begins. Goes online only when the user asks: small packets to three
/// well-known name servers, a few empty requests to one of them, one look-up of a name, a connection to the proxy when one is set,
/// and the page of Microsoft by which Windows itself finds out whether a network wants a sign-in. Nothing about the PC is sent.
/// </summary>
public static class NetworkCheck
{
    internal const string TestPage = "http://www.msftconnecttest.com/connecttest.txt";
    /// <summary>As bytes: a sign-in page in windows-1251 or with a made-up character set cannot be read as text, and that ended the whole measurement.</summary>
    internal static bool Its(byte[] page) => page.AsSpan().IndexOf("Microsoft Connect Test"u8) >= 0;
    private static readonly IPAddress[] Outside = [IPAddress.Parse("1.1.1.1"), IPAddress.Parse("8.8.8.8"), IPAddress.Parse("77.88.8.8")];

    public static async Task<NetworkState> LookAsync(TimeSpan duration, CancellationToken token)
    {
        var none = NetworkPath.Of([], 0);
        var ways = NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback).ToList();
        var chosen = DefaultWay() is { } local ? ways.FirstOrDefault(n => n.GetIPProperties().UnicastAddresses.Any(a => a.Address.Equals(local))) : null;
        var real = chosen is not null && (IsHardware(chosen.Id) || IsSwitch(chosen.Description)) ? chosen : ways.FirstOrDefault(n => IsHardware(n.Id) && Gateway(n) is not null) ?? chosen;
        if (real is null || Address(real) is not { } own || LocalBlocks.SelfMade(own) && Gateway(real) is null)
        {
            // A card that is connected and still leads nowhere is another matter than a cable that is not plugged in.
            // It must have tried: cards that only serve a virtual one are up as well and never get an address.
            var idle = ways.FirstOrDefault(n => IsHardware(n.Id) && Address(n) is { } a && (LocalBlocks.SelfMade(a) || LocalBlocks.ByHand(n)));
            return new(false, idle?.NetworkInterfaceType == NetworkInterfaceType.Wireless80211, none, none, "", double.NaN, double.NaN, 0, 0, "")
                { NoAddress = idle is not null, ByHand = idle is not null && LocalBlocks.ByHand(idle), CardOff = idle is null ? await Task.Run(LocalBlocks.CardOff, token) : "" };
        }
        string tunnel = chosen is not null && chosen != real ? chosen.Name : "";

        var clock = Stopwatch.StartNew();
        var before = real.GetIPStatistics();
        using var traffic = new Traffic();
        var router = Gateway(real) is { } gate ? Series(own, gate, duration, token) : Task.FromResult(none);
        var outside = Outside.Select(a => Series(own, a, duration, token)).ToArray();
        var names = NamesAsync(token);
        var proxy = SystemProxy.DeadAsync(token);
        var portal = PageAsync(TestPage, token);
        var proxied = SystemProxy.WorksAsync(token);
        var hosts = Task.Run(LocalBlocks.Hosts, token);
        var blocked = Task.Run(LocalBlocks.Programs, token);
        bool direct = tunnel.Length == 0; // a tunnel may accept connections by itself
        var reaches = direct ? ReachesAsync(Outside, token) : Task.FromResult(false);
        var six = direct && real.GetIPProperties() is var ip && ip.UnicastAddresses.Any(a => ForInternet(a.Address)) && ip.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetworkV6 && !g.Address.Equals(IPAddress.IPv6Any))
            ? ReachesAsync(OutsideSix, token) : null;
        var through = tunnel.Length > 0 ? ThroughAsync(token) : Task.FromResult((-1, double.NaN));
        var paths = await Task.WhenAll(outside);
        var after = real.GetIPStatistics();
        double seconds = clock.Elapsed.TotalSeconds;
        string program = traffic.Largest();
        var (server, ms) = await through;
        // The tunnel is compared with the same server when that answers, otherwise with the nearest one.
        var best = server >= 0 && paths[server].Answers ? paths[server] : paths.Where(p => p.Answers).OrderBy(p => p.Lost).ThenBy(p => p.Median).FirstOrDefault() ?? paths[0];
        // Company and mobile networks often swallow pings. Connections are answered by the same servers, and take as long.
        if (direct && paths.All(p => !p.Answers) && await reaches) best = await ConnectsAsync([.. Outside.Select(a => new IPEndPoint(a, 443))], TimeSpan.FromSeconds(6), token);
        var (most, set) = CardSpeed(real.Id);
        string dead = await proxy;
        double nameMs = await names;
        bool line = await reaches || paths.Any(p => p.Answers), elsewhere = direct && line && !double.IsFinite(nameMs) && await ElsewhereAsync(token);
        string nameServer = direct ? NameServers(real.GetIPProperties().DnsAddresses) : "";
        return new(true, real.NetworkInterfaceType == NetworkInterfaceType.Wireless80211, await router, best, tunnel, ms, nameMs,
            (after.BytesReceived - before.BytesReceived) * 8 / seconds / 1e6, (after.BytesSent - before.BytesSent) * 8 / seconds / 1e6, program) { LinkMbit = real.Speed > 0 ? real.Speed / 1e6 : 0, CardMbit = most, LinkFixed = set, DeadProxy = dead, ProxyHere = SystemProxy.IsHere(dead),
            Portal = (await portal).Portal, Page = (await portal).Arrived, ClockOff = (await portal).ClockOff, ByHand = LocalBlocks.ByHand(real), Hosts = await hosts, Blocked = await Soon(blocked), Proxied = await proxied, Reaches = line, NameServer = nameServer, NamesElsewhere = elsewhere, DeadSix = six is not null && line && !await six };
    }

    /// <summary>A list of firewall rules can be endless; nobody waits for it.</summary>
    private static async Task<IReadOnlyList<string>> Soon(Task<List<string>> ask)
    {
        try { return await ask.WaitAsync(TimeSpan.FromSeconds(5)); } catch (TimeoutException) { return []; }
    }

    /// <summary>Time to be accepted by the first of these servers that answers, five times a second. Nothing is sent. An attempt that needs more than a second had to be repeated by Windows: a packet was lost.</summary>
    /// <param name="least">So many attempts are made even when the time is over.</param>
    /// <param name="patience">Milliseconds after which an attempt counts as lost.</param>
    internal static async Task<NetworkPath> ConnectsAsync(IReadOnlyList<IPEndPoint> servers, TimeSpan duration, CancellationToken token, int least = 1, int patience = 1000)
    {
        foreach (var server in servers)
        {
            var answers = new List<double>();
            int sent = 0;
            for (var clock = Stopwatch.StartNew(); clock.Elapsed < duration || sent < least; await Task.Delay(200, token))
            {
                sent++;
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
                limit.CancelAfter(patience);
                using var s = new Socket(server.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
                long start = Stopwatch.GetTimestamp();
                try
                {
                    await s.ConnectAsync(server, limit.Token);
                    // A busy PC may notice the end of the patience too late.
                    if (Stopwatch.GetElapsedTime(start).TotalMilliseconds is var ms && ms <= patience) answers.Add(ms);
                }
                catch (Exception ex) when (ex is SocketException || ex is OperationCanceledException && !token.IsCancellationRequested) { /* lost */ }
                if (sent == 2 && answers.Count == 0) break; // this one is not reached; the next
            }
            if (answers.Count > 0) return NetworkPath.Of(answers, sent);
        }
        return NetworkPath.Of([], 2);
    }

    private static readonly IPAddress[] OutsideSix = [IPAddress.Parse("2606:4700:4700::1111"), IPAddress.Parse("2001:4860:4860::8888"), IPAddress.Parse("2a02:6b8::feed:0ff")];

    /// <summary>An address of the newer kind that is good for the whole internet, not only between neighbours, at home or in a tunnel of Windows.</summary>
    internal static bool ForInternet(IPAddress a) => a.AddressFamily == AddressFamily.InterNetworkV6 && (a.GetAddressBytes()[0] & 0xE0) == 0x20 && !a.IsIPv6Teredo;

    /// <summary>
    /// The first two name servers this PC was given. Where none is set Windows tells three addresses that lead nowhere (fec0:0:0:ffff::1
    /// to 3), and nobody could do anything with those.
    /// </summary>
    internal static string NameServers(IEnumerable<IPAddress> told) => string.Join(", ", told.Where(a => !a.IsIPv6SiteLocal).OrderBy(a => a.AddressFamily != AddressFamily.InterNetwork).Take(2));

    /// <summary>Whether one of them accepts a connection. Nothing is sent.</summary>
    private static async Task<bool> ReachesAsync(IPAddress[] servers, CancellationToken token)
    {
        var all = servers.Select(s => SystemProxy.AnswersAsync(s.ToString(), 443, token)).ToList();
        while (all.Count > 0)
        {
            var next = await Task.WhenAny(all);
            if (await next) return true;
            all.Remove(next);
        }
        return false;
    }

    /// <summary>
    /// Hotels, trains and providers whose bill is open answer every plain page with their own. Microsoft's test page has one certain
    /// text, so any other answer comes from somebody on the way. An error of the server proves nothing.
    /// </summary>
    /// <param name="patience">How long an answer may take; for tests on a loaded server.</param>
    internal static async Task<bool> PortalAsync(string page, CancellationToken token, double patience = 8) => (await PageAsync(page, token, patience)).Portal;

    /// <returns>ClockOff: how far this PC is ahead of the server that has sent the true page. Pages kept on the way tell their age.</returns>
    internal static async Task<(bool Portal, TimeSpan? ClockOff, bool Arrived)> PageAsync(string page, CancellationToken token, double patience = 8)
    {
        try
        {
            using var client = new HttpClient(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(Math.Max(5, patience - 3)) }) { Timeout = TimeSpan.FromSeconds(patience), MaxResponseContentBufferSize = 1 << 20 };
            using var answer = await client.GetAsync(page, token);
            int status = (int)answer.StatusCode;
            bool its = status == 200 && Its(await answer.Content.ReadAsByteArrayAsync(token));
            return (status is >= 300 and < 400 or 511 || status == 200 && !its, its && answer.Headers.Date is { } date ? DateTimeOffset.UtcNow - date - (answer.Headers.Age ?? TimeSpan.Zero) : null, true);
        }
        catch (Exception ex) when (ex is HttpRequestException || ex is OperationCanceledException && !token.IsCancellationRequested) { return (false, null, false); }
    }

    /// <summary>Whether a public server looks up the name that the one of this PC did not.</summary>
    private static async Task<bool> ElsewhereAsync(CancellationToken token)
    {
        foreach (var server in Outside)
            try { if (Answered(await Task.Run(() => AskName(MadeUp(), server), token).WaitAsync(TimeSpan.FromSeconds(4), token))) return true; }
            catch (TimeoutException) { /* the next one */ }
        return false;
    }

    /// <summary>Own address on the way Windows would take to the internet. Connecting a datagram socket sends nothing.</summary>
    private static IPAddress? DefaultWay()
    {
        try
        {
            using var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            s.Connect(Outside[0], 53);
            return ((IPEndPoint)s.LocalEndPoint!).Address;
        }
        catch (SocketException) { return null; }
    }

    private static IPAddress? Address(NetworkInterface n) => n.GetIPProperties().UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork)?.Address;
    private static IPAddress? Gateway(NetworkInterface n) => n.GetIPProperties().GatewayAddresses.FirstOrDefault(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any))?.Address;

    /// <summary>With an external switch of Hyper-V, a team of cards or a bridge the real card has no address any more, and Windows goes out through one it has made itself.</summary>
    internal static bool IsSwitch(string description) => description.StartsWith("Hyper-V Virtual Ethernet Adapter", StringComparison.OrdinalIgnoreCase) || description.StartsWith("Microsoft Network Adapter Multiplexor", StringComparison.OrdinalIgnoreCase)
        || description.Contains("MAC Bridge", StringComparison.OrdinalIgnoreCase);

    /// <summary>A name nobody has asked for before. Made of chance: the time the PC has been running would tell something about it.</summary>
    internal static string MadeUp() => $"volt-{Random.Shared.NextInt64(1L << 48):x12}.example.com";

    /// <summary>A real card and not one made by a VPN or a virtual machine.</summary>
    private static bool IsHardware(string id)
    {
        try
        {
            using var cards = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4D36E972-E325-11CE-BFC1-08002BE10318}");
            foreach (string name in cards?.GetSubKeyNames() ?? [])
                try
                {
                    using var card = cards!.OpenSubKey(name);
                    if (card?.GetValue("NetCfgInstanceId") as string == id) return card.GetValue("Characteristics") is int c && (c & 4) != 0;
                }
                catch (System.Security.SecurityException) { /* one of the subkeys is closed to everybody */ }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return false;
    }

    /// <summary>What the driver of the card offers under "Speed & Duplex". Its numbers are the same for every maker.</summary>
    internal static (double Most, bool Fixed) CardSpeed(string id)
    {
        try
        {
            const string cards = @"SYSTEM\CurrentControlSet\Control\Class\{4D36E972-E325-11CE-BFC1-08002BE10318}";
            using var all = Registry.LocalMachine.OpenSubKey(cards);
            foreach (string name in all?.GetSubKeyNames() ?? [])
                try
                {
                    using var card = all!.OpenSubKey(name);
                    if (card?.GetValue("NetCfgInstanceId") as string != id) continue;
                    using var choices = card.OpenSubKey(@"Ndi\params\*SpeedDuplex\enum");
                    return Speeds(choices?.GetValueNames() ?? [], card.GetValue("*SpeedDuplex") as string);
                }
                catch (System.Security.SecurityException) { /* one of the subkeys is closed to everybody */ }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return (0, false);
    }

    internal static (double Most, bool Fixed) Speeds(IEnumerable<string> choices, string? chosen)
    {
        static double Of(string? n) => n switch { "1" or "2" => 10, "3" or "4" => 100, "5" or "6" => 1000, "7" => 10_000, "2500" or "5000" => double.Parse(n, System.Globalization.CultureInfo.InvariantCulture), _ => 0 };
        return (choices.Select(Of).DefaultIfEmpty().Max(), Of(chosen) > 0);
    }

    // ---- pings through a given card ----
    private static Task<NetworkPath> Series(IPAddress from, IPAddress to, TimeSpan duration, CancellationToken token) => Task.Factory.StartNew(() =>
    {
        IntPtr handle = IcmpCreateFile();
        if (handle == new IntPtr(-1)) return NetworkPath.Of([], 0);
        try
        {
            var answers = new List<double>();
            int sent = 0;
            for (var clock = Stopwatch.StartNew(); clock.Elapsed < duration && !token.IsCancellationRequested; Thread.Sleep(150))
            {
                sent++;
                if (Echo(handle, from, to) is { } ms) answers.Add(ms);
                else if (sent == 5 && answers.Count == 0) break; // nobody there: no need to wait a second for each
            }
            return NetworkPath.Of(answers, sent);
        }
        finally { IcmpCloseHandle(handle); }
    }, token, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    /// <summary>
    /// Windows counts this time in steps of half a second and may end it one step early: with 1000 ms an answer after 620 was sometimes a
    /// lost one, and every satellite line looked as if it lost half of its packets.
    /// </summary>
    private const uint Wait = 1500;

    private static unsafe double? Echo(IntPtr handle, IPAddress from, IPAddress to)
    {
        byte* data = stackalloc byte[32], reply = stackalloc byte[256];
        new Span<byte>(data, 32).Clear();
        var options = new Options { Ttl = 128 };
        long start = Stopwatch.GetTimestamp();
        uint n = IcmpSendEcho2Ex(handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, BitConverter.ToUInt32(from.GetAddressBytes()), BitConverter.ToUInt32(to.GetAddressBytes()), data, 32, &options, reply, 256, Wait);
        double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        return n > 0 && *(uint*)(reply + 4) == 0 ? ms : null;
    }

    // ---- through a tunnel ----
    /// <summary>
    /// Many tunnels answer pings and accept connections themselves, on this very PC. Only an answer to an encrypted request
    /// must have come from the other end. Redirects are not followed: each would count the way twice.
    /// </summary>
    private static async Task<(int Server, double Ms)> ThroughAsync(CancellationToken token)
    {
        for (int i = 0; i < Outside.Length; i++)
            try
            {
                using var client = new HttpClient(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(4) }) { Timeout = TimeSpan.FromSeconds(4) };
                var times = new List<double>();
                for (int k = 0; k < 14; k++)
                {
                    long start = Stopwatch.GetTimestamp();
                    using var request = new HttpRequestMessage(HttpMethod.Head, $"https://{Outside[i]}/");
                    using var answer = await client.SendAsync(request, token);
                    if (k > 0) times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds); // the first one also made the connection
                    await Task.Delay(100, token);
                }
                return (i, NetworkPath.Of(times, times.Count).Median);
            }
            catch (Exception ex) when (ex is HttpRequestException || ex is OperationCanceledException && !token.IsCancellationRequested) { /* the next one */ }
        return (-1, double.NaN);
    }

    /// <summary>Asks for a name nobody has asked for before, so that no memory on the way answers. That it does not exist is an answer as well.</summary>
    private static async Task<double> NamesAsync(CancellationToken token)
    {
        double best = double.NaN;
        for (int i = 0; i < 3; i++)
        {
            long start = Stopwatch.GetTimestamp();
            string name = MadeUp();
            try { if (!Answered(await Task.Run(() => AskName(name), token).WaitAsync(TimeSpan.FromSeconds(4), token))) continue; }
            catch (TimeoutException) { continue; }
            double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if (!(best <= ms)) best = ms;
        }
        return best;
    }

    /// <summary>
    /// The usual look-up says "host not found" as well when no server could be reached, so a dead line looked like a quick
    /// answer. This one tells them apart: 0 = found, 9003 = there is no such name, 9501 = the name has no address.
    /// </summary>
    internal static bool Answered(int status) => status is 0 or 9003 or 9501;

    /// <param name="server">Asked instead of the servers Windows has been given; for tests.</param>
    internal static unsafe int AskName(string name, IPAddress? server = null)
    {
        uint* list = stackalloc uint[2] { 1, server is null ? 0 : BitConverter.ToUInt32(server.GetAddressBytes()) };
        int status = DnsQuery(name, 1, 0x8, server is null ? null : list, out IntPtr records, IntPtr.Zero); // an address, not from memory
        if (records != IntPtr.Zero) DnsFree(records, 1);
        return status;
    }

    /// <summary>Which program sends and receives most; needs administrator rights and stays silent without them.</summary>
    private sealed class Traffic : IDisposable
    {
        private readonly TraceEventSession? _session;
        private readonly Dictionary<int, long> _bytes = [];

        public Traffic()
        {
            if (TraceEventSession.IsElevated() != true) return;
            try
            {
                _session = Latency.OwnTraces.Guarded(new TraceEventSession("Volt_Network") { StopOnDispose = true });
                _session.EnableKernelProvider(KernelTraceEventParser.Keywords.NetworkTCPIP);
                void Add(int process, int size) { if (process > 4 && process != Environment.ProcessId) lock (_bytes) _bytes[process] = _bytes.GetValueOrDefault(process) + size; }
                var k = _session.Source.Kernel;
                k.TcpIpRecv += e => Add(e.ProcessID, e.size);
                k.TcpIpSend += e => Add(e.ProcessID, e.size);
                k.UdpIpRecv += e => Add(e.ProcessID, e.size);
                k.UdpIpSend += e => Add(e.ProcessID, e.size);
                new Thread(() => { try { _session.Source.Process(); } catch (Exception) { /* ended */ } }) { IsBackground = true, Name = "Volt.Network" }.Start();
            }
            catch (Exception) { _session?.Dispose(); _session = null; }
        }

        public string Largest()
        {
            _session?.Stop();
            lock (_bytes)
                foreach (var (process, _) in _bytes.OrderByDescending(b => b.Value).Take(3))
                    try { using var p = Process.GetProcessById(process); return p.ProcessName; } catch (Exception) { /* it has ended */ }
            return "";
        }

        public void Dispose() => _session?.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)] private struct Options { public byte Ttl, Tos, Flags, Size; public IntPtr Data; }
    [DllImport("dnsapi.dll", EntryPoint = "DnsQuery_W", CharSet = CharSet.Unicode)] private static extern unsafe int DnsQuery(string name, ushort type, uint options, uint* servers, out IntPtr records, IntPtr reserved);
    [DllImport("dnsapi.dll")] private static extern void DnsFree(IntPtr data, int type);
    [DllImport("iphlpapi.dll")] private static extern IntPtr IcmpCreateFile();
    [DllImport("iphlpapi.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IcmpCloseHandle(IntPtr handle);
    [DllImport("iphlpapi.dll")] private static extern unsafe uint IcmpSendEcho2Ex(IntPtr handle, IntPtr wake, IntPtr routine, IntPtr context, uint from, uint to, byte* data, ushort size, Options* options, byte* reply, uint replySize, uint timeout);
}
