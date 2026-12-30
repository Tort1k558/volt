namespace Volt.Bench;

/// <summary>How much had been written at a moment.</summary>
public readonly record struct WriteSample(double Seconds, long Bytes);

/// <param name="Key">steady, drop, uneven or short (too little to say anything).</param>
/// <param name="StartMBps">Usual speed of the first seconds.</param>
/// <param name="EndMBps">Usual speed at the end.</param>
/// <param name="DropAt">Bytes after which it got slower; 0 when it did not.</param>
public sealed record LongWriteVerdict(string Key, double StartMBps, double EndMBps, long DropAt = 0)
{
    /// <summary>How long a copy of this size would take on the drive, by what was measured.</summary>
    public TimeSpan TimeFor(long bytes)
    {
        double fast = Key == "drop" ? Math.Min(bytes, DropAt) : 0;
        return TimeSpan.FromSeconds((fast > 0 ? fast / (StartMBps * 1e6) : 0) + (bytes - fast) / (EndMBps * 1e6));
    }
}

/// <param name="Disturbed">Other programs had a noticeable share of the drive.</param>
public sealed record LongWriteResult(IReadOnlyList<WriteSample> Samples, LongWriteVerdict Verdict, bool Disturbed);

/// <summary>
/// Writes without a pause, as a large copy does. The usual tests write 1 GB and end long before the fast part of an SSD or a stick is
/// full, so they show 3000 MB/s for a drive that copies a film collection with 150.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public static class LongWrite
{
    private const int Piece = 8 << 20, Pieces = 8, Sector = 4096;
    public static readonly TimeSpan Longest = TimeSpan.FromMinutes(3);
    public const long Most = 100_000_000_000, Least = 2L << 30;

    /// <summary>Half of the free room at most: a drive that is filled to the brim gets slow for another reason. FAT32 knows no file of 4 GB.</summary>
    public static long SizeFor(long free, string fileSystem)
    {
        long size = Math.Min(Math.Min(Most, free / 2), fileSystem.Equals("FAT32", StringComparison.OrdinalIgnoreCase) ? (4L << 30) - Piece : long.MaxValue) / Piece * Piece;
        return size < Least ? 0 : size;
    }

    public static LongWriteResult Run(string directory, long bytes, Action<IReadOnlyList<WriteSample>, double>? report = null, CancellationToken token = default, TimeSpan? longest = null)
    {
        TimeSpan limit = longest ?? Longest;
        bytes = bytes / Piece * Piece;
        Directory.CreateDirectory(directory);
        DiskSpeed.RemoveLeftovers(directory);
        string path = Path.Combine(directory, $"volt-diskspeed-{Guid.NewGuid():N}.tmp");
        // Removed by Windows even when Volt is killed. No buffers of Windows, and nothing counts before the drive has it.
        using var file = File.OpenHandle(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Delete, FileOptions.DeleteOnClose | FileOptions.WriteThrough | (FileOptions)0x20000000);
        RandomAccess.SetLength(file, bytes);
        using var data = new NativeBuffer((long)Piece * Pieces);
        for (int i = 0; i < Pieces; i++) new Random(i).NextBytes(data.AsSpan((long)i * Piece, Piece));
        using var counters = DriveCounters.For(directory);
        var before = counters?.Read();
        var samples = new List<WriteSample> { new(0, 0) };
        var clock = System.Diagnostics.Stopwatch.StartNew();
        long at = 0;
        double judged = 0;
        while (at < bytes && clock.Elapsed < limit)
        {
            token.ThrowIfCancellationRequested();
            var part = data.AsSpan(at / Piece % Pieces * Piece, Piece);
            // No two sectors alike, or a clever controller would save itself the work.
            var words = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, long>(part);
            for (int i = 0; i < words.Length; i += Sector / 8) words[i] = at + i;
            RandomAccess.Write(file, part, at);
            at += Piece;
            double now = clock.Elapsed.TotalSeconds;
            if (now - samples[^1].Seconds < 0.25 && at < bytes) continue;
            samples.Add(new(now, at));
            report?.Invoke(samples.ToArray(), Math.Max((double)at / bytes, now / limit.TotalSeconds));
            if (now - judged < 1) continue;
            judged = now;
            if (Known(samples)) break;
        }
        bool disturbed = before is { } b && counters!.Read() is { } a && a.Bytes - b.Bytes - at > (a.Bytes - b.Bytes) * 0.1;
        return new(samples, Judge(samples), disturbed);
    }

    /// <summary>The fast part is full and the speed behind it is known: more writing would only wear the drive.</summary>
    internal static bool Known(IReadOnlyList<WriteSample> samples) => Judge(samples) is { Key: "drop" } v && samples[^1].Seconds - samples.First(s => s.Bytes >= v.DropAt).Seconds >= 15;

    public static LongWriteVerdict Judge(IReadOnlyList<WriteSample> samples)
    {
        var speeds = PerSecond(samples);
        double whole = samples.Count > 1 && samples[^1].Seconds > 0 ? samples[^1].Bytes / samples[^1].Seconds / 1e6 : 0;
        if (speeds.Count < 8) return new(speeds.Count < 3 ? "short" : "steady", whole, whole);
        double start = Median(speeds.Take(3)), end = Median(speeds.Skip(speeds.Count - Math.Max(5, speeds.Count / 5)));
        if (end < start * 0.6)
        {
            // The second that parts fast and slow best. When it does not part them well, the speed goes up and down.
            double middle = Math.Sqrt(start * Math.Max(end, start / 1000));
            int slowBehind = speeds.Count(s => s < middle), fastBefore = 0, best = slowBehind, cut = 0;
            for (int i = 0; i < speeds.Count; i++)
            {
                if (speeds[i] < middle) slowBehind--; else fastBefore++;
                if (fastBefore + slowBehind > best) (best, cut) = (fastBefore + slowBehind, i + 1);
            }
            if (cut > 0 && best >= speeds.Count * 0.85) return new("drop", Median(speeds.Take(cut)), Median(speeds.Skip(cut)), At(samples, cut));
        }
        var sorted = speeds.Order().ToList();
        double low = sorted[sorted.Count / 10], high = sorted[sorted.Count * 9 / 10];
        return low < high * 0.4 ? new("uneven", high, low) : new("steady", whole, whole);
    }

    /// <summary>MB/s of every full second. One request may take longer than that on a slow stick, so the way between two samples is divided evenly.</summary>
    public static List<double> PerSecond(IReadOnlyList<WriteSample> samples)
    {
        var list = new List<double>();
        for (int second = 1; samples.Count > 1 && second <= samples[^1].Seconds; second++) list.Add((At(samples, second) - At(samples, second - 1)) / 1e6);
        return list;
    }

    private static long At(IReadOnlyList<WriteSample> samples, double seconds)
    {
        for (int i = 1; i < samples.Count; i++)
            if (samples[i].Seconds >= seconds && samples[i].Seconds > samples[i - 1].Seconds)
                return samples[i - 1].Bytes + (long)((samples[i].Bytes - samples[i - 1].Bytes) * (seconds - samples[i - 1].Seconds) / (samples[i].Seconds - samples[i - 1].Seconds));
        return samples[^1].Bytes;
    }

    private static double Median(IEnumerable<double> values) { var s = values.Order().ToList(); return s[s.Count / 2]; }
}
