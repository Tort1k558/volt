using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using Volt.Core.Analysis;
using Volt.Windows.Crashes;

namespace Volt.Windows.Inventory;

/// <summary>
/// Collects what Windows knows about sleep. Asks the system itself and the fields of its log, and never the sentences of powercfg, which
/// are translated. Changes nothing.
/// </summary>
public static class SleepFacts
{
    private const int Days = 30;

    public static SleepState Look(bool noGraphicsDriver)
    {
        var wakes = Try(WakeUps.Read) ?? [];
        var asleep = wakes.Where(w => w.FromSleep).ToList();
        var waker = WakeUps.Judge(wakes);
        var stops = Try(() => StopHistory.Read(Days).Stops) ?? [];
        var last = asleep.MaxBy(w => w.WokeUtc);
        return new()
        {
            CanSleep = CanSleep(Capabilities()), NoGraphicsDriver = noGraphicsDriver, AfterMinutes = AfterMinutes(), KeptBy = Try(StayAwake.Now),
            WakerKind = waker?.Kind ?? "", WakerName = waker?.Name ?? "", WakerTimes = waker?.Times ?? 0, WakerLastUtc = waker?.LastUtc ?? default,
            Died = stops.Count(s => s.Asleep), Blind = Blind(stops, asleep.Select(w => w.WokeUtc).ToList()), Loss = StandbyLoss.Of(Try(Standbys) ?? []),
            LastWakeUtc = last?.WokeUtc, LastWakeBy = last is null ? "" : last.Timer.Length > 0 ? last.Timer : last.Device,
        };
    }

    private static T? Try<T>(Func<T> ask) where T : class?
    {
        try { return ask(); } catch (Exception) { return null; } // one source less; the others still answer
    }

    /// <summary>Switched off with the button within ten minutes after waking: nobody does that with a PC that shows a picture, at least not twice.</summary>
    internal static int Blind(IEnumerable<SuddenStop> stops, IReadOnlyList<DateTime> wokeUtc) =>
        stops.Count(s => s.Kind == "button" && (s.BootUtc ?? s.TimeUtc) is var boot && wokeUtc.Any(w => w <= boot && boot - w <= TimeSpan.FromMinutes(10)));

    // ---- what the PC can do ----
    /// <summary>S1, S2, S3 or modern standby ("AoAc") in SYSTEM_POWER_CAPABILITIES; an empty answer counts as yes.</summary>
    internal static bool CanSleep(byte[] c) => c.Length < 21 || c[3] != 0 || c[4] != 0 || c[5] != 0 || c[20] != 0;
    private static byte[] Capabilities()
    {
        var able = new byte[128];
        return GetPwrCapabilities(able) ? able : [];
    }

    /// <summary>The setting "sleep after" of the plan in use, in minutes; 0 = never.</summary>
    internal static int? AfterMinutes()
    {
        if (!GetSystemPowerStatus(out var status) || PowerGetActiveScheme(IntPtr.Zero, out IntPtr plan) != 0) return null;
        try
        {
            Guid sleep = new("238c9fa8-0aad-41ed-83f4-97be242c8f20"), after = new("29f6c1db-86da-48c5-9fdb-f2b67b1f44da");
            uint error = status.OnMains == 0 ? PowerReadDCValueIndex(IntPtr.Zero, plan, ref sleep, ref after, out uint seconds) : PowerReadACValueIndex(IntPtr.Zero, plan, ref sleep, ref after, out seconds);
            return error != 0 ? null : seconds == 0 ? 0 : (int)Math.Max(1, seconds / 60);
        }
        finally { LocalFree(plan); }
    }

    // ---- modern standby ----
    /// <summary>Windows writes down each beginning (506) and end (507) with the charge of the battery.</summary>
    private static List<Standby> Standbys()
    {
        var notes = new List<(int Id, Dictionary<string, string> Data)>();
        using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName,
            $"*[System[Provider[@Name='Microsoft-Windows-Kernel-Power'] and (EventID=506 or EventID=507) and TimeCreated[timediff(@SystemTime) <= {WakeUps.Days * 86_400_000L}]]]"));
        for (var e = reader.ReadEvent(); e is not null; e = reader.ReadEvent()) using (e) notes.Add((e.Id, Fields(e.ToXml())));
        return Pair(notes);
    }

    internal static Dictionary<string, string> Fields(string xml) =>
        XElement.Parse(xml).Descendants().Where(x => x.Name.LocalName == "Data" && x.Attribute("Name") is not null).GroupBy(x => x.Attribute("Name")!.Value).ToDictionary(g => g.Key, g => g.First().Value.Trim());

    /// <param name="notes">Oldest first.</param>
    internal static List<Standby> Pair(IEnumerable<(int Id, Dictionary<string, string> Data)> notes)
    {
        var list = new List<Standby>();
        Dictionary<string, string>? begin = null;
        foreach (var (id, data) in notes)
        {
            if (id == 506) { begin = data; continue; }
            // Older versions of Windows 10 do not note the charge; then nothing is claimed.
            if (begin is not null && Number(begin, "BatteryRemainingCapacityOnEnter") is { } from && Number(data, "BatteryRemainingCapacityOnExit") is { } to
                && Number(data, "BatteryFullChargeCapacityOnExit") is > 0 and var full && Number(data, "DurationInUs") is > 0 and var length)
                list.Add(new(TimeSpan.FromMilliseconds(length / 1000), 100 * (from - to) / full, Number(data, "DripsResidencyInUs") is { } rest ? Math.Clamp(rest / length, 0, 1) : double.NaN,
                    !data.GetValueOrDefault("PowerStateAc", "").Equals("false", StringComparison.OrdinalIgnoreCase)));
            begin = null;
        }
        return list;
        static double? Number(Dictionary<string, string> d, string name) => double.TryParse(d.GetValueOrDefault(name), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus { public byte OnMains, Flag, Percent, Saver; public int Left, Full; }

    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetSystemPowerStatus(out PowerStatus status);
    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr memory);
    [DllImport("powrprof.dll")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool GetPwrCapabilities([Out] byte[] capabilities);
    [DllImport("powrprof.dll")] private static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr plan);
    [DllImport("powrprof.dll")] private static extern uint PowerReadACValueIndex(IntPtr root, IntPtr plan, ref Guid group, ref Guid setting, out uint value);
    [DllImport("powrprof.dll")] private static extern uint PowerReadDCValueIndex(IntPtr root, IntPtr plan, ref Guid group, ref Guid setting, out uint value);
}
