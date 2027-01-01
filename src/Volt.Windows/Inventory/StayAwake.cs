using Volt.Windows.Interop;
using Volt.Windows.Optimization;

namespace Volt.Windows.Inventory;

/// <summary>"What keeps my computer awake?" Every program that wants no sleep has to tell Windows, and Windows tells administrators.</summary>
public static class StayAwake
{
    /// <summary>Names of programs, services and drivers; null without administrator rights.</summary>
    public static List<string>? Now() => ProcessInfo.IsElevated() ? Parse(Shell.Run("powercfg.exe", "/requests"), Path.GetFileName(Environment.ProcessPath)) : null;

    /// <summary>
    /// The sections have the same names in every language, those of a program begin with "[PROCESS]" and so on; everything else is text for
    /// people. "EXECUTION" only lets apps of the Store go on working and keeps nothing awake.
    /// </summary>
    internal static List<string> Parse(string output, string? own = null)
    {
        var names = new List<string>();
        bool counts = false;
        foreach (string line in output.Split('\n').Select(l => l.Trim()))
        {
            // French writes "DISPLAY :", with a space that is mostly one of a kind of its own.
            if (line.EndsWith(':') && line[..^1].TrimEnd() is { Length: > 0 } section && !section.Any(char.IsWhiteSpace)) { counts = section is "DISPLAY" or "SYSTEM" or "AWAYMODE"; continue; }
            if (!counts || line.Length < 3 || line[0] != '[' || line.IndexOf(']') is not (> 0 and var end)) continue;
            string name = line[(end + 1)..].Trim(), extra = "";
            if (name.EndsWith(')') && name.LastIndexOf(" (", StringComparison.Ordinal) is > 0 and var open) (name, extra) = (name[..open], name[(open + 2)..^1]);
            if (name.StartsWith('\\')) name = name[(name.LastIndexOf('\\') + 1)..];
            // Many services share one program; the name of the service says more.
            if (name.Equals("svchost.exe", StringComparison.OrdinalIgnoreCase) && extra.Length > 0) name = extra;
            if (name.Length > 0 && !name.Equals(own, StringComparison.OrdinalIgnoreCase) && !names.Contains(name, StringComparer.OrdinalIgnoreCase)) names.Add(name);
        }
        return names;
    }
}
