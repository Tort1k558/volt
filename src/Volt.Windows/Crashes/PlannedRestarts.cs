using System.Diagnostics.Eventing.Reader;

namespace Volt.Windows.Crashes;

/// <param name="By">File name of the program that asked for it, for example "setup.exe".</param>
/// <param name="Update">It was Windows Update.</param>
public sealed record PlannedRestart(DateTime TimeUtc, string By, bool Update);

/// <summary>
/// "My PC restarted by itself, who did that?" Windows notes it for every orderly end. Shown is only what a program asked for: whoever
/// used the start menu knows it himself.
/// </summary>
public static class PlannedRestarts
{
    private const int Asked = 1074, GivenUp = 1075;
    /// <summary>Programs of Windows through which a person restarts or switches off.</summary>
    private static readonly HashSet<string> ByHand = new(StringComparer.OrdinalIgnoreCase)
        { "explorer.exe", "winlogon.exe", "logonui.exe", "startmenuexperiencehost.exe", "shellexperiencehost.exe", "runtimebroker.exe", "sihost.exe", "systemsettings.exe", "taskmgr.exe", "wininit.exe", "csrss.exe" };
    private static readonly HashSet<string> Updates = new(StringComparer.OrdinalIgnoreCase)
        { "mousocoreworker.exe", "usocoreworker.exe", "usoclient.exe", "trustedinstaller.exe", "tiworker.exe", "wuauclt.exe", "musnotification.exe", "musnotificationux.exe", "setuphost.exe" };

    /// <summary>The last one within these days; null when there was none or the log cannot be read.</summary>
    public static PlannedRestart? Last(int days = 30)
    {
        try
        {
            var notes = new List<(DateTime, int, string, string)>();
            using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName, $"*[System[Provider[@Name='User32'] and (EventID={Asked} or EventID={GivenUp}) and TimeCreated[timediff(@SystemTime) <= {days * 86_400_000L}]]]"));
            for (var e = reader.ReadEvent(); e is not null; e = reader.ReadEvent())
                using (e) notes.Add((e.TimeCreated?.ToUniversalTime() ?? default, e.Id, Text(e, 0), Text(e, 3)));
            return Last(notes);
        }
        catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException) { return null; }
    }

    private static string Text(EventRecord e, int at) => e.Properties.Count > at ? e.Properties[at].Value?.ToString() ?? "" : "";

    internal static PlannedRestart? Last(IEnumerable<(DateTime Utc, int Id, string Program, string Reason)> notes)
    {
        PlannedRestart? last = null;
        foreach (var n in notes.OrderBy(n => n.Utc))
        {
            if (n.Id == GivenUp) { last = null; continue; } // somebody stopped it in time
            // "C:\Windows\Explorer.EXE (NAME-OF-THE-PC)"
            string path = System.Text.RegularExpressions.Regex.Replace(n.Program, @" \([^()]*\)$", ""), name = Path.GetFileName(path);
            if (name.Length == 0 || ByHand.Contains(name)) continue;
            // The services of Windows share one program; the reason "operating system" tells that it was an update.
            bool shared = name.Equals("svchost.exe", StringComparison.OrdinalIgnoreCase), system = Major(n.Reason) == 2;
            if (shared && !system) continue;
            last = new(n.Utc, name, shared || Updates.Contains(name));
        }
        return last;
    }

    private static uint Major(string reason) =>
        uint.TryParse(reason.Replace("0x", "", StringComparison.OrdinalIgnoreCase), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out uint code) ? code >> 16 & 0xFF : 0;
}
