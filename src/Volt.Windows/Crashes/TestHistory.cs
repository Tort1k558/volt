using System.Text.Json;

namespace Volt.Windows.Crashes;

/// <summary>A saved test of Volt: when it started and its record.</summary>
public sealed record TestRun(DateTime StartedUtc, string Json);

/// <summary>What Volt's own tests say about memory and processor.</summary>
/// <param name="LastPassUtc">Last test without errors that covered the memory and ran long enough to mean something.</param>
public sealed record TestHistory(long MemoryErrors, long CpuErrors, DateTime? LastPassUtc)
{
    /// <summary>Starts of tests during which the PC went down.</summary>
    public IReadOnlyList<DateTime> CutUtc { get; init; } = [];
    /// <summary>A shorter run without errors proves nothing.</summary>
    public const double MinPassSeconds = 600;

    /// <param name="stress">Runs of the stability check.</param>
    /// <param name="memory">Runs of the memory test.</param>
    /// <param name="changedUtc">Last change the user has marked; errors from before it describe a PC that no longer exists.</param>
    public static TestHistory Read(IEnumerable<TestRun> stress, IEnumerable<TestRun> memory, DateTime? changedUtc)
    {
        long ram = 0, cpu = 0;
        DateTime? pass = null;
        var down = new List<DateTime>();
        void Take(TestRun run, bool memoryTest)
        {
            if (changedUtc is { } changed && run.StartedUtc < changed) return;
            try
            {
                using var json = JsonDocument.Parse(run.Json);
                var r = json.RootElement;
                if (r.ValueKind != JsonValueKind.Object) return;
                double Number(string name) => r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
                long errors = (long)Number("errors");
                bool covered = memoryTest || r.TryGetProperty("memory", out var m) && m.ValueKind == JsonValueKind.True;
                double seconds = memoryTest ? Number("minutes") * 60 : Number("durationSeconds");
                // The PC went down in the middle: certainly not a pass.
                if (r.TryGetProperty("interrupted", out var cut) && cut.ValueKind == JsonValueKind.True)
                {
                    down.Add(run.StartedUtc);
                    if (errors == 0) return;
                }
                // Stopped by somebody, by heat or by a silent sensor: what would have come later nobody knows.
                bool ended = !r.TryGetProperty("stopReason", out var why) || why.ValueKind != JsonValueKind.String || why.GetString() == "TimeLimit";
                // "Thorough" is a big word for a test of a small part. Older tests did not note how much it was.
                var (tested, total) = memoryTest ? (Number("memory"), Number("total")) : (Number("memoryCovered"), Number("memoryTotal"));
                bool most = total <= 0 || tested >= total * 0.6;
                if (errors == 0) { if (covered && ended && most && seconds >= MinPassSeconds && (pass is null || run.StartedUtc > pass)) pass = run.StartedUtc; }
                else if (!covered || OnlyProcessor(r)) cpu += errors;
                else ram += errors;
            }
            catch (JsonException) { /* a damaged record says nothing */ }
        }
        foreach (var run in stress) Take(run, false);
        foreach (var run in memory) Take(run, true);
        return new(ram, cpu, pass) { CutUtc = down };
    }

    private static bool OnlyProcessor(JsonElement run) =>
        run.TryGetProperty("recentErrors", out var list) && list.ValueKind == JsonValueKind.Array && list.GetArrayLength() > 0
        && list.EnumerateArray().All(e => e.ValueKind == JsonValueKind.Object && e.TryGetProperty("Worker", out var w) && w.ValueKind == JsonValueKind.String && w.GetString()!.StartsWith("CPU", StringComparison.Ordinal));
}
