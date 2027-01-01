using System.Diagnostics;
using System.Runtime.InteropServices;
using Volt.Core.Analysis;
using Volt.Windows.Latency;

/// <summary>"volt-cli blackbox": checks the flight recorder on delays whose culprit is known, on real Windows.</summary>
internal static class BlackBoxCli
{
    /// <summary>
    /// "volt-cli blackbox hold &lt;seconds&gt; &lt;with|without&gt; &lt;ring in MB&gt;": records as in a game, with the calls of drivers or without, and
    /// tells what fits into the ring. Used by tools/dev/blackbox-cost.ps1.
    /// </summary>
    private static int Hold(double seconds, bool drivers, int megabytes)
    {
        if (!FlightRecorder.IsSupported) { Console.WriteLine("administrator rights are required"); return 1; }
        using var recorder = new FlightRecorder(megabytes, drivers);
        recorder.Start();
        Thread.Sleep(TimeSpan.FromSeconds(seconds));
        string file = Path.Combine(Path.GetTempPath(), $"volt-hold-{Environment.ProcessId}.etl");
        var clock = Stopwatch.StartNew();
        var trace = recorder.Save(file)!;
        double saved = clock.Elapsed.TotalMilliseconds;
        recorder.Stop();
        long bytes = new FileInfo(file).Length;
        var cpu = Process.GetCurrentProcess().TotalProcessorTime;
        var d = FlightRecorder.Read(trace);
        File.Delete(file);
        double kept = (d.End - d.Start) / 1000;
        string top = string.Join(", ", d.Drivers.SelectMany(x => x.Parts).GroupBy(x => x.Name).OrderByDescending(g => g.Sum(x => x.Ms)).Take(5).Select(g => $"{(g.Key.Length > 0 ? g.Key : "?")} {g.Sum(x => x.Ms) / kept / 10:0.00} %"));
        Console.WriteLine(FormattableString.Invariant($"HOLD {(drivers ? "with" : "without")} drivers, ring {megabytes} MB: {kept:0.0} s kept in {bytes / 1048576.0:0.0} MB, {bytes / 1048576.0 / kept:0.00} MB/s; saving {saved:0} ms, reading {(Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalSeconds:0.0} s of processor time; switches {d.Switches.Count / kept:0}/s, driver stretches {d.Drivers.Count / kept:0}/s, longest {d.Drivers.Select(x => x.End - x.Start).DefaultIfEmpty(0).Max():0.00} ms; {top}"));
        return 0;
    }

    public static int Run(string[] args)
    {
        if (args is ["hold", var seconds, var kind, var ring]) return Hold(double.Parse(seconds, System.Globalization.CultureInfo.InvariantCulture), kind == "with", int.Parse(ring, System.Globalization.CultureInfo.InvariantCulture));
        using var output = args.Length > 0 ? new StreamWriter(args[0]) { AutoFlush = true } : null;
        void Print(string line) { Console.WriteLine(line); output?.WriteLine(line); }
        if (!FlightRecorder.IsSupported) { Print("administrator rights are required"); return 1; }
        try
        {
            using var recorder = new FlightRecorder();
            recorder.Start();
            Thread.Sleep(3000);

            // 1. victim → middle → worker that computes for 180 ms.
            int victim = 0, middle = 0, worker = 0;
            using var first = new ManualResetEvent(false);
            using var second = new ManualResetEvent(false);
            double from = 0, to = 0;
            var fromUtc = DateTime.UtcNow;
            var threads = new[]
            {
                new Thread(() => { victim = (int)GetCurrentThreadId(); from = Now(); fromUtc = DateTime.UtcNow; first.WaitOne(); to = Now(); }),
                new Thread(() => { middle = (int)GetCurrentThreadId(); second.WaitOne(); first.Set(); }),
                new Thread(() => { worker = (int)GetCurrentThreadId(); Thread.Sleep(20); var s = Stopwatch.StartNew(); while (s.ElapsedMilliseconds < 180) { } second.Set(); }),
            };
            foreach (var t in threads) t.Start();
            foreach (var t in threads) t.Join();

            // 2. a thread that only sleeps: no program may be blamed.
            int sleeper = 0;
            var sleep = new Thread(() => { sleeper = (int)GetCurrentThreadId(); Thread.Sleep(150); });
            sleep.Start();
            sleep.Join();

            // 3. uncached reads: the drive and the file must be named.
            string file = Path.Combine(Path.GetTempPath(), "volt-blackbox-test.bin");
            File.WriteAllBytes(file, new byte[64 << 20]);
            int reader = 0;
            var read = new Thread(() =>
            {
                reader = (int)GetCurrentThreadId();
                const FileOptions noBuffering = (FileOptions)0x20000000;
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1, noBuffering);
                unsafe
                {
                    byte* memory = (byte*)NativeMemory.AlignedAlloc(1 << 20, 4096);
                    for (int i = 0; i < 64; i++) RandomAccess.Read(stream.SafeFileHandle, new Span<byte>(memory, 1 << 20), (long)i << 20);
                    NativeMemory.AlignedFree(memory);
                }
            });
            read.Start();
            read.Join();

            var clock = Stopwatch.StartNew();
            var data = recorder.Dump(Path.GetTempPath());
            File.Delete(file);
            if (data is null) { Print("no dump"); return 1; }
            Print($"dump and read {clock.ElapsedMilliseconds} ms; {(data.End - data.Start) / 1000:0.0} s kept; switches {data.Switches.Count}, wake-ups {data.Readies.Count}, drive {data.Disk.Count}, frames {data.Presents.Count}; still recording: {recorder.Running}");
            var chain = new WaitChain(data);
            string Name(int t) => (data.Threads.TryGetValue(t, out var o) ? o.Name : "?") + "/" + t;
            ChainResult Explain(string title, int thread)
            {
                var own = data.Switches.Where(s => s.OldThread == thread || s.NewThread == thread).ToList();
                if (own.Count == 0) { Print($"{title}: thread not in the trace"); return new(thread, 0, 0, []); }
                var r = chain.Explain(thread, own[0].T, own[^1].T);
                Print($"{title}: {r.Ms:0.0} ms");
                foreach (var p in r.Parts.Take(4)) Print($"   {p.Ms,7:0.0} ms {p.Kind} {string.Join(" > ", p.Path.Select(Name))} {p.Detail}");
                return r;
            }
            var a = Explain("chain", victim);
            double shift = a.From - (fromUtc - data.StartUtc).TotalMilliseconds;
            Print($"clock difference {shift:0.0} ms: {(Math.Abs(shift) < 20 ? "ok" : "WRONG")}");
            var b = Explain("sleep", sleeper);
            var c = Explain("read", reader);
            // On a busy PC the worker is pushed off the processor now and then; that time is still spent on the worker.
            bool okA = a.Main?.Kind == ChainKind.Cpu && a.Main.Path.SequenceEqual([victim, middle, worker])
                && a.Parts.Where(p => p.Thread == worker && p.Kind is ChainKind.Cpu or ChainKind.Queue).Sum(p => p.Ms) > 170;
            bool okB = b.Main is { Kind: ChainKind.Device or ChainKind.Unknown, Ms: > 140 };
            bool okC = c.Parts.Any(p => p.Kind == ChainKind.Disk && p.Detail.EndsWith("volt-blackbox-test.bin", StringComparison.OrdinalIgnoreCase));
            Print($"culprit of a chain: {(okA ? "ok" : "WRONG")}; sleep blames nobody: {(okB ? "ok" : "WRONG")}; drive and file: {(okC ? "ok" : "WRONG")}");
            foreach (var g in data.Presents.GroupBy(p => p.Process).OrderByDescending(g => g.Count()).Take(4))
            {
                int thread = g.GroupBy(p => p.Thread).OrderByDescending(x => x.Count()).First().Key;
                Print($"frames: {Name(thread)} {g.Count()}");
                if (chain.LongestDelay(g.Key, 0, 1) is { } d)
                {
                    var r = chain.Explain(d.Thread, d.From, d.To);
                    Print($"   longest {r.Ms:0.0} ms: {string.Join("; ", r.Parts.Take(3).Select(p => $"{p.Ms:0.0} {p.Kind} {string.Join(" > ", p.Path.Select(Name))} {p.Detail}"))}");
                }
            }
            return okA && okB && okC ? 0 : 1;
        }
        catch (Exception ex) { Print(ex.ToString()); return 1; }
    }

    private static double Now() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
}
