using System.Globalization;
using System.Management;
using Microsoft.Win32;
using Volt.Windows.Network;

namespace Volt.Windows.Inventory;

/// <param name="Status">The JOB_STATUS bits of Windows.</param>
public sealed record WaitingJob(string Printer, int Id, uint Status, DateTime SubmittedUtc);

/// <param name="State">The PRINTER_STATUS bits of Windows.</param>
/// <param name="Host">Address of a printer in the network, "" for all others.</param>
public sealed record PrinterFacts(string Name, uint State, bool Offline, string Host = "", int Port = 0);

/// <param name="Kind">paused, itself, address, offline or stuck.</param>
public sealed record PrintTrouble(string Kind, string Printer, int Jobs, DateTime SinceUtc, string Host = "");

/// <param name="Service">"disabled", "stopped" (although it should run) or "".</param>
public sealed record PrintState(string Service, IReadOnlyList<PrintTrouble> Troubles);

/// <summary>Documents that wait for a printer and do not come out. Windows shows "Error" and nothing else, although it mostly knows more.</summary>
public static class PrintCheck
{
    /// <summary>A printer that warms up or prints a long document needs a while.</summary>
    internal static readonly TimeSpan Patience = TimeSpan.FromMinutes(10);

    public static PrintState Read()
    {
        const string wmi = @"\\.\root\cimv2";
        string service = "";
        PatientQuery.Run(wmi, "SELECT State FROM Win32_Service WHERE Name='Spooler'", o => service = o["State"] as string ?? "");
        using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\Spooler"))
            // Without the service nothing is asked: the question itself would start it.
            if (service != "Running") return new(ServiceTrouble(service, key?.GetValue("Start") as int?, TimeSpan.FromMilliseconds(Environment.TickCount64)), []);

        var jobs = new List<WaitingJob>();
        PatientQuery.Run(wmi, "SELECT Name, JobId, StatusMask, TimeSubmitted FROM Win32_PrintJob", o =>
        {
            string name = o["Name"] as string ?? "";
            int comma = name.LastIndexOf(", ", StringComparison.Ordinal); // "name of the printer, number of the job"
            if (comma > 0 && o["TimeSubmitted"] is string time)
                jobs.Add(new(name[..comma], Convert.ToInt32(o["JobId"], CultureInfo.InvariantCulture), Convert.ToUInt32(o["StatusMask"] ?? 0u, CultureInfo.InvariantCulture), ManagementDateTimeConverter.ToDateTime(time).ToUniversalTime()));
        });
        if (Waiting(jobs, DateTime.UtcNow).Count == 0) return new("", []);

        var ports = new Dictionary<string, (string Host, int Port)>(StringComparer.OrdinalIgnoreCase);
        PatientQuery.Run(wmi, "SELECT Name, HostAddress, PortNumber FROM Win32_TCPIPPrinterPort", o =>
        {
            if (o["Name"] is string name && o["HostAddress"] is string { Length: > 0 } host) ports[name] = (host, Convert.ToInt32(o["PortNumber"] ?? 9100, CultureInfo.InvariantCulture));
        });
        var printers = new List<PrinterFacts>();
        PatientQuery.Run(wmi, "SELECT Name, PrinterState, WorkOffline, PortName FROM Win32_Printer", o =>
        {
            var (host, port) = ports.GetValueOrDefault(o["PortName"] as string ?? "", ("", 0));
            printers.Add(new(o["Name"] as string ?? "", Convert.ToUInt32(o["PrinterState"] ?? 0u, CultureInfo.InvariantCulture), o["WorkOffline"] is true, host, port));
        });
        return new("", Judge(jobs, printers, DateTime.UtcNow, Answers));
    }

    /// <summary>Many printers take one connection at a time, so a busy one refuses it; a ping it answers all the same.</summary>
    private static bool Answers(string host, int port)
    {
        if (SystemProxy.AnswersAsync(host, port, default).GetAwaiter().GetResult()) return true;
        using var ping = new System.Net.NetworkInformation.Ping();
        for (int i = 0; i < 2; i++)
            try { if (ping.Send(host, 1000).Status == System.Net.NetworkInformation.IPStatus.Success) return true; }
            catch (System.Net.NetworkInformation.PingException) { return false; } // the name is not known
        return false;
    }

    /// <summary>Windows starts it by itself when a program asks for printers, so one that is set to "manual" and rests is in order.</summary>
    internal static string ServiceTrouble(string state, int? start, TimeSpan sinceBoot) =>
        start == 4 ? "disabled" : state == "Stopped" && start == 2 && sinceBoot > Patience ? "stopped" : "";

    private const uint JobPaused = 0x1, JobError = 0x2, JobDeleting = 0x4, JobPrinting = 0x10, JobOffline = 0x20, JobPaper = 0x40, JobPrinted = 0x80, JobBlocked = 0x200, JobHelp = 0x400, JobComplete = 0x1000;
    private const uint Paused = 0x1, Jam = 0x8, PaperOut = 0x10, PaperProblem = 0x40, NoToner = 0x40000, Help = 0x100000, DoorOpen = 0x400000;

    /// <summary>The first document of every queue when it has been there for long, and how many wait. Printed ones may be kept in the list on purpose.</summary>
    internal static List<(WaitingJob First, int Count)> Waiting(IEnumerable<WaitingJob> jobs, DateTime nowUtc) =>
        jobs.Where(j => (j.Status & (JobPrinted | JobComplete)) == 0).GroupBy(j => j.Printer, StringComparer.OrdinalIgnoreCase)
            .Select(g => (First: g.OrderBy(j => j.SubmittedUtc).ThenBy(j => j.Id).First(), Count: g.Count()))
            .Where(q => nowUtc - q.First.SubmittedUtc >= Patience).ToList();

    /// <summary>
    /// It looks as if it were being printed, which a long document really is. Windows says the same for a minute at a time while it tries
    /// a printer again that is not there.
    /// </summary>
    private static bool SeemsToPrint(WaitingJob j) => (j.Status & JobPrinting) != 0 && (j.Status & (JobPaused | JobError | JobDeleting | JobOffline | JobPaper | JobBlocked | JobHelp)) == 0;

    /// <param name="answers">Whether the printer in the network accepts a connection; asked only when documents wait for it.</param>
    internal static List<PrintTrouble> Judge(IEnumerable<WaitingJob> jobs, IReadOnlyList<PrinterFacts> printers, DateTime nowUtc, Func<string, int, bool> answers)
    {
        var found = new List<PrintTrouble>();
        foreach (var (first, count) in Waiting(jobs, nowUtc))
        {
            var p = printers.FirstOrDefault(p => p.Name.Equals(first.Printer, StringComparison.OrdinalIgnoreCase)) ?? new(first.Printer, 0, false);
            string kind = ((p.State & Paused) | (first.Status & JobPaused)) != 0 ? "paused"
                : (p.State & (Jam | PaperOut | PaperProblem | NoToner | Help | DoorOpen)) != 0 || (first.Status & JobPaper) != 0 ? "itself"
                : p.Host.Length > 0 && !answers(p.Host, p.Port) ? "address"
                : p.Offline || (first.Status & JobOffline) != 0 ? "offline" : "stuck";
            if (kind == "stuck" && SeemsToPrint(first)) continue;
            found.Add(new(kind, first.Printer, count, first.SubmittedUtc, p.Host));
        }
        return found;
    }
}
