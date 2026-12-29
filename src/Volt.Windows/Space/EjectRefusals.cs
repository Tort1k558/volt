using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using Volt.Windows.Inventory;

namespace Volt.Windows.Space;

/// <param name="Programs">File names of the programs that were in the way, the last first.</param>
/// <param name="Running">Those of them that still run.</param>
public sealed record EjectRefusal(DateTime TimeUtc, IReadOnlyList<string> Programs, IReadOnlyList<string> Running);

/// <summary>
/// "This device is currently in use", and the window of Windows does not say by what. Its log does (Kernel-PnP, event 225). Everybody who
/// sits at the PC may read it.
/// </summary>
public static class EjectRefusals
{
    internal sealed record Note(DateTime TimeUtc, int Pid, string Program, string Device);

    public static EjectRefusal? Last(TimeSpan within)
    {
        var notes = new List<Note>();
        try
        {
            using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName, $"*[System[Provider[@Name='Microsoft-Windows-Kernel-PnP'] and EventID=225 and TimeCreated[timediff(@SystemTime) <= {(long)within.TotalMilliseconds}]]]"));
            for (var e = reader.ReadEvent(); e is not null; e = reader.ReadEvent())
                using (e) if (Understand(e.TimeCreated?.ToUniversalTime() ?? DateTime.MinValue, BootPerformance.Data(e.ToXml())) is { } note) notes.Add(note);
        }
        catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException) { return null; }
        return Judge(notes, IsStorage, IsRunning);
    }

    internal static Note? Understand(DateTime time, Dictionary<string, string> data)
    {
        string program = data.GetValueOrDefault("ProcessName") ?? "", device = data.GetValueOrDefault("DeviceInstance") ?? "";
        return program.Length > 0 && device.Length > 0 && int.TryParse(data.GetValueOrDefault("ProcessId"), out int pid) ? new(time, pid, program[(program.LastIndexOf('\\') + 1)..], device) : null;
    }

    internal static EjectRefusal? Judge(IEnumerable<Note> notes, Func<string, bool> isStorage, Func<Note, bool> isRunning)
    {
        // Games that hold a gamepad and drivers being replaced stand in the same log.
        var mine = notes.Where(n => isStorage(n.Device)).OrderByDescending(n => n.TimeUtc).ToList();
        if (mine.Count == 0) return null;
        // One attempt is noted once for every program in the way.
        var last = mine.Where(n => mine[0].TimeUtc - n.TimeUtc < TimeSpan.FromMinutes(1)).ToList();
        static List<string> Names(IEnumerable<Note> n) => n.Select(x => x.Program).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return new(mine[0].TimeUtc, Names(last), Names(last.Where(isRunning)));
    }

    /// <summary>A stick is noted as "USBSTOR\Disk...", or as the USB device it sits on, and then only its driver tells what it is.</summary>
    internal static bool IsStorage(string device)
    {
        if (device.StartsWith(@"USBSTOR\", StringComparison.OrdinalIgnoreCase) || device.StartsWith(@"SCSI\Disk", StringComparison.OrdinalIgnoreCase) || device.StartsWith(@"STORAGE\Volume", StringComparison.OrdinalIgnoreCase)) return true;
        if (!device.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\" + device);
            return key?.GetValue("Service") is string driver && (driver.Equals("USBSTOR", StringComparison.OrdinalIgnoreCase) || driver.Equals("UASPStor", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return false; }
    }

    private static bool IsRunning(Note note)
    {
        // The number alone may belong to another program by now.
        try { using var p = Process.GetProcessById(note.Pid); return Path.GetFileNameWithoutExtension(note.Program).Equals(p.ProcessName, StringComparison.OrdinalIgnoreCase) || note.Pid == 4; }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return false; }
    }
}
