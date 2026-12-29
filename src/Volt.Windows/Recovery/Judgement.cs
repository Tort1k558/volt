using System.Diagnostics;

namespace Volt.Windows.Recovery;

/// <summary>
/// Decides what is left of every lost file. Whether its space is taken follows from the tables; whether its content is
/// still there needs a look at the drive: at the beginning, and for types without a known beginning at up to three more
/// places when that one is empty. There can be hundreds of thousands of files, so the places are read in the order of the
/// drive, near ones together and none twice.
/// </summary>
internal static class Judgement
{
    private const int Sample = 4096, MostAtOnce = 1 << 20;
    /// <summary>A slow hard disk is not read for ever: what has not been looked at stays "likely" and is checked when it is saved.</summary>
    private static readonly TimeSpan Longest = TimeSpan.FromMinutes(2);

    private enum Header : byte { Unread, Fits, Differs, Unknown }
    private static Header Of(string extension, ReadOnlySpan<byte> data) =>
        FileCheck.HeaderFits(extension, data) switch { true => Header.Fits, false => Header.Differs, _ => FileCheck.IsNoise(extension, data) ? Header.Differs : Header.Unknown };
    private readonly record struct Place(long Offset, int File, int Bytes, bool First);

    private sealed class Look
    {
        public Header Header;
        /// <summary>Something other than zeros was seen.</summary>
        public volatile bool Content;
        /// <summary>A place that the drive did not give, or that was leapt over: the zeros there are not those of the file.</summary>
        public volatile Reading Worst;
    }

    public static void Run(LostVolume volume, List<LostFile> files, Dictionary<LostFile, long> claimed, FreeSweep? sweep, int parallel, Action<double> progress, CancellationToken token, int gap = 0)
    {
        var clock = Stopwatch.StartNew();
        if (gap <= 0) gap = parallel == 1 ? 512 << 10 : 4 << 10; // see VolumeSource.Gap
        var looks = new Look?[files.Count];
        var threads = new ParallelOptions { MaxDegreeOfParallelism = parallel, CancellationToken = token };
        var first = new List<Place>();
        var others = new List<Place>();
        var single = new List<int>();
        for (int i = 0; i < files.Count; i++)
        {
            var f = files[i];
            if (f.InRecord is { } inside) { f.State = inside.Fits ? LostState.Whole : LostState.Likely; continue; }
            long stored = f.Extents.Where(e => e.Offset >= 0).Sum(e => e.Length);
            long gone = Math.Min(stored, (f.Existing ? 0 : f.Extents.Sum(volume.Occupied)) + claimed.GetValueOrDefault(f));
            if (stored > 0) f.Intact *= 1 - (double)gone / stored;
            if (f.Intact <= 0.0001 || f.Extents.Count == 0) { (f.State, f.Intact, f.Extents) = (LostState.Lost, 0, f.Extents.Take(1).ToArray()); continue; }
            looks[i] = new();
            if (stored == 0) { looks[i]!.Content = true; continue; } // nothing but holes: nothing to look at
            if (Where(f, 0) is { } place) (FileCheck.Knows(f.Extension) ? first : others).Add(new(place.Offset, i, place.Bytes, true));
            else single.Add(i);
        }

        long total = Math.Max(1, first.Count + others.Count + single.Count), done = 0;
        void Advance(int n) { long now = Interlocked.Add(ref done, n); progress(Math.Min(0.99, (double)now / total)); }
        bool Late() => clock.Elapsed >= Longest;

        void Judge(in Place p, ReadOnlySpan<byte> data)
        {
            var look = looks[p.File]!;
            if (volume.Bytes.How(p.Offset, p.Bytes) is not Reading.Fine and var how) { if (how > look.Worst) look.Worst = how; return; }
            if (data.ContainsAnyExcept((byte)0)) look.Content = true;
            if (p.First) look.Header = Of(files[p.File].Extension, data);
        }
        void Read(List<Place> places)
        {
            token.ThrowIfCancellationRequested();
            if (places.Count == 0) return;
            if (sweep is not null)
            {
                // What the search through the free space has already seen to be empty need not be read again.
                var empty = new byte[Sample];
                places.RemoveAll(p =>
                {
                    if (!sweep.IsEmpty(p.Offset, p.Bytes)) return false;
                    Judge(p, empty.AsSpan(0, p.Bytes));
                    Interlocked.Increment(ref done);
                    return true;
                });
            }
            places.Sort((a, b) => a.Offset.CompareTo(b.Offset));
            var runs = new List<(int From, int To)>();
            long end = 0;
            for (int i = 0, from = 0; i <= places.Count; i++)
            {
                if (i > from && (i == places.Count || places[i].Offset > end + gap || places[i].Offset + places[i].Bytes - places[from].Offset > MostAtOnce)) { runs.Add((from, i)); from = i; end = 0; }
                if (i < places.Count) end = Math.Max(end, places[i].Offset + places[i].Bytes);
            }
            Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(runs, System.Collections.Concurrent.EnumerablePartitionerOptions.NoBuffering), threads, () => new byte[MostAtOnce], (run, _, buffer) =>
            {
                if (Late()) return buffer;
                long at = places[run.From].Offset;
                int length = 0;
                for (int i = run.From; i < run.To; i++) length = Math.Max(length, (int)(places[i].Offset - at) + places[i].Bytes);
                volume.Bytes.Read(at, buffer.AsSpan(0, length));
                for (int i = run.From; i < run.To; i++) Judge(places[i], buffer.AsSpan((int)(places[i].Offset - at), places[i].Bytes));
                Advance(run.To - run.From);
                return buffer;
            }, _ => { });
        }

        // Types that can be recognised first, in case the time runs out.
        Read(first);
        var unknown = others.Select(p => p.File).ToList();
        Read(others);
        for (int k = 1; k < 4; k++)
        {
            var next = new List<Place>();
            foreach (int i in unknown)
                if (looks[i] is { Content: false, Header: not Header.Unread } && Where(files[i], k) is { } place) next.Add(new(place.Offset, i, place.Bytes, false));
            total += next.Count;
            Read(next);
        }

        // Compressed files and the few that lie awkwardly.
        Parallel.ForEach(single, threads, () => new byte[Sample], (i, _, buffer) =>
        {
            Alone(files[i], looks[i], buffer, Late());
            if (looks[i] is { Content: false } look)
                foreach (var e in files[i].Extents) if (e.Offset >= 0 && volume.Bytes.How(e.Offset, e.Length) is var how && how > look.Worst) (look.Worst, look.Header) = (how, Header.Unread);
            Advance(1);
            return buffer;
        }, _ => { });

        for (int i = 0; i < files.Count; i++)
        {
            if (looks[i] is not { } look) continue;
            var f = files[i];
            bool damaged = f.Encrypted || f.Intact < 0.9999 || look.Worst == Reading.Dead, differs = look.Header == Header.Differs;
            f.Zeros = look.Header != Header.Unread && !look.Content && look.Worst == Reading.Fine;
            f.State = f.Zeros ? LostState.Lost : damaged || differs ? LostState.Damaged : look.Header == Header.Fits && !f.Guessed ? LostState.Whole : LostState.Likely;
        }
        progress(1);
    }

    /// <summary>The k-th of four places spread over a file, on the drive. Null when it has to be read as a stream.</summary>
    private static (long Offset, int Bytes)? Where(LostFile f, int k)
    {
        if (f.CompressionUnit > 0) return null;
        long at = (f.Size - 1) * k / 3 / Sample * Sample;
        if (k > 0 && at == (f.Size - 1) * (k - 1) / 3 / Sample * Sample) return null; // the same as before
        int bytes = (int)Math.Min(Sample, f.Size - at);
        if (at + bytes > f.Valid) return null;
        foreach (var e in f.Extents)
        {
            if (at < e.Length) return e.Offset >= 0 && at + bytes <= e.Length ? (e.Offset + at, bytes) : null;
            at -= e.Length;
        }
        return null;
    }

    private static void Alone(LostFile f, Look? look, byte[] buffer, bool late)
    {
        if (late || look is null) return;
        using var stream = f.Open();
        for (int k = 0; k < 4 && !look.Content; k++)
        {
            stream.Position = Math.Max(0, (f.Size - buffer.Length) * k / 3);
            int n = stream.ReadAtLeast(buffer, (int)Math.Min(buffer.Length, f.Size), throwOnEndOfStream: false);
            if (buffer.AsSpan(0, n).ContainsAnyExcept((byte)0)) look.Content = true;
            if (k > 0) continue;
            look.Header = Of(f.Extension, buffer.AsSpan(0, n));
            // A picture or an archive never begins with 4 KB of nothing; looking at more places would only cost time.
            if (!look.Content && look.Header == Header.Differs) break;
        }
    }
}
