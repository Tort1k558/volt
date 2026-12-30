using System.Globalization;
using System.Security.Principal;
using System.Xml;

namespace Volt.Windows.Inventory;

/// <summary>What one process used in the first 90 seconds after signing in.</summary>
public sealed record StartedProgram(string Path, double CpuSeconds, double Megabytes);

/// <summary>
/// The numbers behind "startup impact" in the Task Manager. Windows notes the processor time and the bytes of every program after
/// each sign-in and shows only "High", which it says from one second or 3 MB on, so nearly everything is "High". Administrators only.
/// </summary>
public static class StartupCost
{
    /// <summary>The programs of the last starts of whoever is signed in, the newest first; empty when Windows does not tell.</summary>
    public static List<List<StartedProgram>> Read()
    {
        try
        {
            using var own = WindowsIdentity.GetCurrent();
            string folder = Path.Combine(Environment.SystemDirectory, "WDI", "LogFiles", "StartupInfo");
            return Read(folder, own.User?.Value ?? "", DateTime.UtcNow);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return []; }
    }

    internal static List<List<StartedProgram>> Read(string folder, string user, DateTime nowUtc)
    {
        var starts = new List<List<StartedProgram>>();
        if (user.Length == 0 || !Directory.Exists(folder)) return starts;
        foreach (var file in new DirectoryInfo(folder).GetFiles(user + "_StartupInfo*.xml").Where(f => nowUtc - f.LastWriteTimeUtc < TimeSpan.FromDays(60)).OrderByDescending(f => f.LastWriteTimeUtc))
            try { using var text = file.OpenRead(); if (Parse(text) is { Count: > 0 } programs) starts.Add(programs); }
            catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException) { /* written at this moment, or cut off */ }
        return starts;
    }

    internal static List<StartedProgram> Parse(Stream text)
    {
        var found = new List<StartedProgram>();
        using var xml = XmlReader.Create(text, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, IgnoreWhitespace = true, CheckCharacters = false });
        string path = "";
        double cpu = 0, bytes = 0;
        while (!xml.EOF)
        {
            if (xml.NodeType == XmlNodeType.Element && xml.Name == "Process") (path, cpu, bytes) = (xml.GetAttribute("Name") ?? "", 0, 0);
            else if (xml.NodeType == XmlNodeType.EndElement && xml.Name == "Process" && path.Length > 0) found.Add(new(path, cpu / 1e6, bytes / (1 << 20)));
            else if (xml.NodeType == XmlNodeType.Element && xml.Name is "CpuUsage" or "DiskUsage")
            {
                bool time = xml.Name == "CpuUsage";
                // Reads up to the next element already, so nothing may be skipped after it.
                double value = double.TryParse(xml.ReadElementContentAsString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0;
                if (time) cpu = value; else bytes = value;
                continue;
            }
            xml.Read();
        }
        return found;
    }

    /// <summary>
    /// Programs of Windows that run others: three entries through "rundll32.exe" would each be told the cost of all three. The notes do not
    /// say which was which, so none gets it.
    /// </summary>
    private static bool RunsOthers(string path) => Path.GetFileName(path).ToLowerInvariant() is "rundll32.exe" or "cmd.exe" or "conhost.exe" or "powershell.exe" or "pwsh.exe" or "wscript.exe" or "cscript.exe" or "mshta.exe" or "msiexec.exe" or "regsvr32.exe";

    /// <summary>
    /// What the program and everything it starts from its own folder used, as the middle value of the starts in which it ran; null when
    /// it ran in none of them.
    /// </summary>
    public static (double CpuSeconds, double Megabytes)? Of(IReadOnlyList<List<StartedProgram>> starts, Func<string, bool> belongs)
    {
        var sums = starts.Select(s => s.Where(p => !RunsOthers(p.Path) && belongs(p.Path)).ToList()).Where(p => p.Count > 0).Select(p => (Cpu: p.Sum(x => x.CpuSeconds), Mb: p.Sum(x => x.Megabytes))).ToList();
        return sums.Count == 0 ? null : (sums.Select(s => s.Cpu).Order().ElementAt(sums.Count / 2), sums.Select(s => s.Mb).Order().ElementAt(sums.Count / 2));
    }
}
