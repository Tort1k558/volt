using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Volt.Core.Model;
using Volt.Core.Sampling;
using Volt.Core.Testing;
using Volt.Storage.Export;
using Volt.Windows.Sources;

internal static class Serve
{
    private static SensorHub CreateHub(int periodMs) =>
        new([new WindowsNativeSource(), new LhmSource(), new StorageHealthSource()], periodMs);

    /// <summary>volt-cli record --seconds 60 --out run.csv|run.json — records without the UI.</summary>
    public static int Record(string[] args)
    {
        int seconds = int.Parse(Arg(args, "--seconds") ?? "60", CultureInfo.InvariantCulture);
        string output = Arg(args, "--out") ?? "volt-record.csv";
        using var hub = CreateHub(1000);
        hub.Open();
        var builder = new SessionBuilder(hub.Devices, hub.Metrics);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var start = DateTime.UtcNow;
        Console.Error.WriteLine($"Recording {hub.Metrics.Count} metrics for {seconds} s…");
        for (int i = 0; i <= seconds; i++)
        {
            builder.AddFrame(hub.PollOnce(clock.ElapsedMilliseconds, DateTime.UtcNow));
            long wait = (i + 1) * 1000L - clock.ElapsedMilliseconds;
            if (i < seconds && wait > 0) Thread.Sleep((int)wait);
        }
        // The configuration is part of the trace: some rules (base clock) and comparisons need it.
        Volt.Core.Model.ConfigSnapshot? snapshot = null;
        try { snapshot = Volt.Windows.Inventory.InventoryService.Capture(false); } catch (Exception) { }
        var data = builder.Build(new SessionInfo { Name = "volt-cli", StartedUtc = start, PeriodMs = 1000, Status = SessionStatus.Completed, Snapshot = snapshot });
        var (events, checks) = Volt.Core.Diagnostics.RuleEngine.Run(data);
        data.Events.AddRange(events);
        data.Checks.AddRange(checks);
        if (output.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            File.WriteAllText(output, JsonExporter.Export(data, new ExportOptions { AppVersion = "cli" }));
        else
        {
            using var w = new StreamWriter(output, false, new UTF8Encoding(true));
            CsvExporter.Export(data, w);
        }
        Console.Error.WriteLine($"Saved {output}; events: {events.Count}");
        return 0;
    }

    /// <summary>
    /// volt-cli serve --port 9183 — Prometheus text exposition at http://127.0.0.1:port/metrics.
    /// Listens on the loopback interface only.
    /// </summary>
    public static int Prometheus(string[] args)
    {
        int port = int.Parse(Arg(args, "--port") ?? "9183", CultureInfo.InvariantCulture);
        using var hub = CreateHub(1000);
        hub.Open();
        hub.Start();
        var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();
        Console.Error.WriteLine($"Serving {hub.Metrics.Count} metrics at http://127.0.0.1:{port}/metrics (Ctrl+C to stop)");
        while (true)
        {
            using var client = listener.AcceptTcpClient();
            using var stream = client.GetStream();
            var request = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true).ReadLine() ?? "";
            string body = request.Contains("/metrics", StringComparison.Ordinal) ? Exposition(hub) : "Volt exporter: see /metrics\n";
            byte[] payload = Encoding.UTF8.GetBytes(body);
            string header = $"HTTP/1.1 200 OK\r\nContent-Type: text/plain; version=0.0.4; charset=utf-8\r\nContent-Length: {payload.Length}\r\nConnection: close\r\n\r\n";
            stream.Write(Encoding.ASCII.GetBytes(header));
            stream.Write(payload);
        }
    }

    internal static string Exposition(SensorHub hub)
    {
        var sb = new StringBuilder();
        var inv = CultureInfo.InvariantCulture;
        var live = hub.Live.Snapshot();
        sb.Append("# HELP volt_sensor Sensor value in its unit (see the unit label).\n# TYPE volt_sensor gauge\n");
        for (int i = 0; i < hub.Metrics.Count && i < live.Length; i++)
        {
            if (live[i].Status != SampleStatus.Ok) continue;
            var m = hub.Metrics[i];
            string device = hub.Devices.FirstOrDefault(d => d.Key == m.DeviceKey)?.Name ?? m.DeviceKey;
            sb.Append("volt_sensor{device=\"").Append(Escape(device)).Append("\",metric=\"").Append(Escape(m.Name))
              .Append("\",key=\"").Append(Escape(m.Key)).Append("\",unit=\"").Append(Escape(m.Unit))
              .Append("\",role=\"").Append(m.Role).Append("\"} ").Append(live[i].Value.ToString("R", inv)).Append('\n');
        }
        return sb.ToString();
    }

    private static string Escape(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", " ");

    private static string? Arg(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
