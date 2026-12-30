using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace Volt.Windows.Network;

/// <summary>
/// The proxy that browsers and many programs take from Windows. A program for a VPN sets it and, when it crashes or is removed,
/// leaves it behind: no page opens any more, while pings and games work.
/// </summary>
public static class SystemProxy
{
    /// <summary>"host:port" of the proxy that is set and does not answer; "" when none is set or it does.</summary>
    public static async Task<string> DeadAsync(CancellationToken token) =>
        Server(Configured()) is { } proxy && !await AnswersAsync(proxy.Host, proxy.Port, token) ? $"{proxy.Host}:{proxy.Port}" : "";

    /// <summary>This PC itself: then a program that runs here should answer.</summary>
    public static bool IsHere(string address) =>
        address.StartsWith("127.", StringComparison.Ordinal) || address.StartsWith("localhost:", StringComparison.OrdinalIgnoreCase) || address.StartsWith("[::1]", StringComparison.Ordinal);

    /// <summary>
    /// The one that pages with https go through: "host:port" for everything, or a list like "http=a:80;https=b:80;socks=c:1080".
    /// Without an entry for them such pages do not use a proxy, unless there is a SOCKS server.
    /// </summary>
    internal static (string Host, int Port)? Server(string? setting)
    {
        string? all = null, secure = null, socks = null;
        foreach (string part in (setting ?? "").Split([';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int equals = part.IndexOf('=');
            string value = part[(equals + 1)..];
            switch (equals < 0 ? "" : part[..equals].ToLowerInvariant())
            {
                case "": all ??= value; break;
                case "https": secure ??= value; break;
                case "socks": socks ??= value; break;
            }
        }
        string? chosen = all ?? secure ?? socks;
        if (string.IsNullOrEmpty(chosen)) return null;
        int scheme = chosen.IndexOf("://", StringComparison.Ordinal);
        bool sox = chosen == socks || scheme > 0 && chosen.StartsWith("socks", StringComparison.OrdinalIgnoreCase);
        if (scheme >= 0) chosen = chosen[(scheme + 3)..];
        chosen = chosen.TrimEnd('/');
        int colon = chosen.LastIndexOf(':');
        if (colon <= chosen.LastIndexOf(']')) return chosen.Length > 0 ? (chosen, sox ? 1080 : 80) : null;
        return colon > 0 && int.TryParse(chosen[(colon + 1)..], out int port) && port is > 0 and < 65536 ? (chosen[..colon], port) : null;
    }

    /// <summary>Whether anybody accepts a connection there. Nothing is sent.</summary>
    internal static async Task<bool> AnswersAsync(string host, int port, CancellationToken token)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(host.Trim('[', ']'), port, limit.Token);
            return true;
        }
        catch (SocketException) { return false; }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return false; }
    }

    /// <summary>Asked the way browsers do it, so that rules of a company and the settings of a dial-up line count as well.</summary>
    private static string? Configured()
    {
        if (!WinHttpGetIEProxyConfigForCurrentUser(out var c)) return null;
        try { return Marshal.PtrToStringUni(c.Proxy); }
        finally { foreach (IntPtr text in new[] { c.Script, c.Proxy, c.Bypass }) if (text != IntPtr.Zero) GlobalFree(text); }
    }

    [StructLayout(LayoutKind.Sequential)] private struct Config { public int AutoDetect; public IntPtr Script, Proxy, Bypass; }
    [DllImport("winhttp.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool WinHttpGetIEProxyConfigForCurrentUser(out Config config);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalFree(IntPtr memory);
}
