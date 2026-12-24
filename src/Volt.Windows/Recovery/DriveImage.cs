using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace Volt.Windows.Recovery;

/// <summary>A drive that remembers which places it could not read.</summary>
internal interface ICopySource : IBlockSource
{
    bool Closely { get; set; }
    IReadOnlyList<(long From, long To)> Dead { get; }
    IReadOnlyList<(long From, long To)> Skipped { get; }
    void Assume(IEnumerable<(long From, long To)> dead);
}

/// <param name="Missing">Bytes that could not be read; zeros stand in their place.</param>
/// <param name="Stopped">Null when the copy is complete, otherwise "user", "full", "target" or "source".</param>
/// <param name="Done">Share of the drive that was gone through, 0..1.</param>
public sealed record ImageResult(string Path, long Missing, string? Stopped, double Done);

public readonly record struct ImageProgress(double Done, long Bytes, long Total, long Missing, bool Retrying);

/// <summary>
/// Copies a failing drive into a file once, so that every later search leaves the drive alone. First everything that can be
/// read easily, then the damaged places closely. Such drives like to disappear in the middle: the state is noted next to the
/// file, and the next attempt goes on from there without trying any dead place again.
/// </summary>
public static class DriveImage
{
    internal sealed record Map(long Length, string Mark, long Done, List<long[]> Dead, List<long[]> Todo, bool Complete)
    {
        /// <summary>Places of the file that hold no content of the drive.</summary>
        public IEnumerable<(long From, long To)> Holes => Dead.Concat(Todo).Select(x => (x[0], x[1])).Concat(Done < Length ? [(Done, Length)] : []);
    }

    public const string MapSuffix = ".map";
    private const int Chunk = 4 << 20;

    internal static Map? ReadMap(string image)
    {
        try { return File.Exists(image + MapSuffix) ? JsonSerializer.Deserialize<Map>(File.ReadAllText(image + MapSuffix)) : null; }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    public static ImageResult Copy(string root, string folder, Action<ImageProgress>? progress, CancellationToken token)
    {
        if (LostPartition.Parse(root) is { } lost)
        {
            if (LostPartitions.Covers(lost, folder)) throw new InvalidOperationException("same-drive");
            using var disk = new VolumeSource(lost.Device);
            return Copy(new PartSource(disk, lost.Start, lost.Length), Path.Combine(folder, "Volt copy partition.img"), progress, token);
        }
        if (FileRecovery.SameVolume(root, folder)) throw new InvalidOperationException("same-drive");
        using var source = new VolumeSource(FileRecovery.DeviceOf(root));
        return Copy(source, Path.Combine(folder, $"Volt copy {new string(root.Where(char.IsLetterOrDigit).Take(1).ToArray())}.img"), progress, token);
    }

    internal static ImageResult Copy(ICopySource source, string path, Action<ImageProgress>? progress, CancellationToken token)
    {
        long length = source.Length;
        var first = new byte[64 << 10];
        source.Read(0, first);
        string mark = Convert.ToHexString(SHA256.HashData(first))[..16];
        // An unfinished copy of this very drive goes on; anything else is left alone.
        string stem = path[..^4];
        for (int i = 2; File.Exists(path) && !(ReadMap(path) is { Complete: false } m && m.Length == length && m.Mark == mark); i++) path = $"{stem} ({i}).img";
        var map = ReadMap(path);
        long done = map?.Done ?? 0;
        var todo = map?.Todo.Select(x => (From: x[0], To: x[1])).ToList() ?? [];
        source.Assume(map?.Dead.Select(x => (x[0], x[1])) ?? []);
        string? stopped = null;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        FileStream? file = null;
        long Missing() => source.Dead.Sum(x => x.To - x.From);
        try
        {
            file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, 1);
            // Empty space of the drive then takes no room in the file (NTFS only).
            DeviceIoControl(file.SafeFileHandle, 0x000900C4, IntPtr.Zero, 0, IntPtr.Zero, 0, out _, IntPtr.Zero);
            if (file.Length != length) file.SetLength(length);
            var buffer = new byte[Chunk];
            source.Closely = false;
            while (done < length)
            {
                token.ThrowIfCancellationRequested();
                Write(done, (int)Math.Min(Chunk, length - done));
                done = Math.Min(length, done + Chunk);
                Tell(false);
            }
            todo.AddRange(source.Skipped);
            source.Closely = true;
            while (todo.Count > 0)
            {
                token.ThrowIfCancellationRequested();
                // Small pieces: whoever waits here sees that something happens.
                var (from, to) = todo[0];
                int n = (int)Math.Min(1 << 20, to - from);
                Write(from, n);
                if (from + n >= to) todo.RemoveAt(0); else todo[0] = (from + n, to);
                Tell(true);
            }

            void Write(long at, int n)
            {
                var part = buffer.AsSpan(0, n);
                source.Read(at, part);
                if (!part.ContainsAnyExcept((byte)0)) return; // the file holds zeros there already
                RandomAccess.Write(file!.SafeFileHandle, part, at);
            }
            void Tell(bool retrying)
            {
                progress?.Invoke(new((double)done / length, done, length, Missing() + (retrying ? todo : source.Skipped).Sum(x => x.To - x.From), retrying));
                if (clock.ElapsedMilliseconds < 15_000) return;
                Note(false);
                clock.Restart();
            }
        }
        catch (OperationCanceledException) { stopped = "user"; }
        catch (DriveGoneException) { stopped = "source"; }
        catch (IOException ex) when (file is not null && Reason(ex) is not null) { stopped = Reason(ex); }
        finally
        {
            try { if (file is not null && stopped != "target") Note(stopped is null); }
            catch (IOException) { /* the target is gone or full; the note from before still holds */ }
            finally { try { file?.Dispose(); } catch (IOException) { } }
        }
        return new(path, Missing() + Open().Sum(x => x.To - x.From), stopped, (double)done / length);

        string? Reason(IOException ex) => (ex.HResult & 0xFFFF) is 112 or 39 ? "full" : Directory.Exists(Path.GetDirectoryName(path)) ? null : "target";
        // Until the first pass is through, what it has leapt over is known to the source only.
        List<(long From, long To)> Open() => source.Closely ? todo : [.. todo, .. source.Skipped];
        void Note(bool complete)
        {
            file!.Flush(flushToDisk: true); // first the content, then the note that says it is there
            var state = new Map(length, mark, done, source.Dead.Select(x => new[] { x.From, x.To }).ToList(), Open().Where(x => x.From < done).Select(x => new[] { x.From, Math.Min(x.To, done) }).ToList(), complete);
            string temp = path + MapSuffix + ".tmp";
            using (var s = new FileStream(temp, FileMode.Create, FileAccess.Write)) { s.Write(JsonSerializer.SerializeToUtf8Bytes(state)); s.Flush(flushToDisk: true); }
            File.Move(temp, path + MapSuffix, overwrite: true);
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, IntPtr input, uint inputSize, IntPtr output, uint outputSize, out uint returned, IntPtr overlapped);
}
