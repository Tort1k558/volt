using System.Net;
using System.Net.NetworkInformation;
using System.Reflection;

namespace Volt.Windows.Network;

/// <summary>
/// What on this PC itself can keep the internet away: a card that is switched off, sites led elsewhere, programs that are locked out.
/// The line is fine then, and nothing that is measured shows it. Only read, needs no administrator rights.
/// </summary>
public static class LocalBlocks
{
    /// <summary>The network cards somebody has switched off in Windows (code 22).</summary>
    internal static string CardOff()
    {
        try
        {
            using var search = new System.Management.ManagementObjectSearcher(@"root\cimv2", "SELECT Name, PNPDeviceID FROM Win32_NetworkAdapter WHERE PhysicalAdapter=TRUE AND ConfigManagerErrorCode=22");
            using var all = search.Get();
            var names = new List<string>();
            foreach (System.Management.ManagementBaseObject o in all) using (o) if (o["Name"] is string { Length: > 0 } n && IsCard(o["PNPDeviceID"] as string)) names.Add(n);
            return string.Join(", ", names.Distinct().Take(2));
        }
        catch (Exception ex) when (ex is System.Management.ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException) { return ""; }
    }

    /// <summary>Windows calls the cards of VPNs, virtual machines and Bluetooth physical as well. Those hang on no bus: Windows has made them up. Named are they and not the buses, of which servers have some of their own.</summary>
    internal static bool IsCard(string? id) => id is { Length: > 0 } && !new[] { @"ROOT\", @"SWD\", "BTH", "{" }.Any(b => id.StartsWith(b, StringComparison.OrdinalIgnoreCase));

    /// <summary>Windows gives itself such an address (169.254…) when no router has answered.</summary>
    internal static bool SelfMade(IPAddress a) => a.GetAddressBytes() is [169, 254, _, _];

    /// <summary>Whether the address was entered by hand instead of being given by the router.</summary>
    internal static bool ByHand(NetworkInterface n)
    {
        try { return n.GetIPProperties().GetIPv4Properties() is { IsDhcpEnabled: false }; }
        catch (NetworkInformationException) { return false; }
    }

    // ---- the hosts file ----
    public static string HostsFile => Path.Combine(Environment.SystemDirectory, @"drivers\etc\hosts");

    internal static List<string> Hosts()
    {
        try { return Sites(File.ReadLines(HostsFile).Take(200_000)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>Names of the internet that the file answers itself. Names of this PC and of devices at home have no dot or belong to nobody outside.</summary>
    internal static List<string> Sites(IEnumerable<string> lines)
    {
        string me = Environment.MachineName + ".";
        string[] own = [".local", ".lan", ".home", ".internal", ".test", ".localhost", ".localdomain", ".home.arpa"];
        var found = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // lists against advertising have more than a hundred thousand lines
        foreach (string line in lines)
        {
            string[] parts = line.Split('#')[0].Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || !IPAddress.TryParse(parts[0], out _)) continue;
            foreach (string name in parts.Skip(1))
                if (name.Contains('.') && !name.StartsWith(me, StringComparison.OrdinalIgnoreCase) && !IPAddress.TryParse(name, out _) && !own.Any(o => name.EndsWith(o, StringComparison.OrdinalIgnoreCase)) && seen.Add(name)) found.Add(name);
        }
        return found;
    }

    // ---- the firewall of Windows ----
    private const int Out = 2, Block = 0, AnyProtocol = 256, Tcp = 6;

    /// <summary>Programs whose whole way out is blocked by a rule in force. Rules for single addresses or ports are left out: they hardly ever keep a program offline.</summary>
    internal static List<string> Programs()
    {
        var found = new List<string>();
        try
        {
            if (Type.GetTypeFromProgID("HNetCfg.FwPolicy2") is not { } type || Activator.CreateInstance(type) is not { } policy) return found;
            static object? Get(object o, string name, params object[] args) => o.GetType().InvokeMember(name, BindingFlags.GetProperty, null, o, args);
            int now = (int)Get(policy, "CurrentProfileTypes")!;
            if (!new[] { 1, 2, 4 }.Any(p => (now & p) != 0 && Get(policy, "FirewallEnabled", p) is true)) return found;
            foreach (object rule in (System.Collections.IEnumerable)Get(policy, "Rules")!)
            {
                if (!Shuts(name => Get(rule, name), now) || Get(rule, "ApplicationName") is not string path) continue;
                path = Environment.ExpandEnvironmentVariables(path);
                if (File.Exists(path) && Path.GetFileNameWithoutExtension(path) is var name && !found.Contains(name, StringComparer.OrdinalIgnoreCase)) found.Add(name);
            }
        }
        catch (Exception ex) when (ex is TargetInvocationException or System.Runtime.InteropServices.COMException or InvalidCastException or MissingMethodException) { /* another firewall, or the service is off: nothing is claimed */ }
        return found;
    }

    /// <summary>Whether this rule keeps its program away from the whole internet. One for a single service names the program of all of them, and one for a kind of card only counts there.</summary>
    internal static bool Shuts(Func<string, object?> rule, int now) => rule("Direction") is Out && rule("Action") is Block && rule("Enabled") is true && ((int)rule("Profiles")! & now) != 0
        && rule("ApplicationName") is string { Length: > 0 } && rule("Protocol") is AnyProtocol or Tcp && Whole(rule("RemoteAddresses")) && Whole(rule("RemotePorts"))
        && rule("serviceName") is null or "" && rule("InterfaceTypes") is null or "" or "All";

    private static bool Whole(object? what) => what is null or "" or "*";
}
