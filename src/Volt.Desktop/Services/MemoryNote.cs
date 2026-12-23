using System.IO;
using System.Text.Json;
using Volt.Bench;

namespace Volt.Desktop.Services;

/// <summary>State of a running memory test as it was a few seconds ago.</summary>
public sealed record MemoryNoteEntry(DateTime StartedUtc, DateTime SeenUtc, int Pass, int Passes, double Minutes, long Errors, long Tested, long Memory);

/// <summary>
/// Keeps the state of a running memory test on the drive. Bad memory likes to take the whole PC down, and then the errors
/// found until then, and the fact itself, must not be lost.
/// </summary>
public sealed class MemoryNote(string directory)
{
    public const string FileName = "memory.running";
    private readonly string _file = Path.Combine(directory, FileName);

    public void Write(DateTime startedUtc, MemoryTestStatus s, int passes, long memory)
    {
        try
        {
            string partial = _file + ".tmp";
            using (var stream = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                JsonSerializer.Serialize(stream, new MemoryNoteEntry(startedUtc, DateTime.UtcNow, s.Pass, passes, s.Elapsed.TotalMinutes, s.Errors, s.TestedBytes, memory));
                stream.Flush(flushToDisk: true);
            }
            File.Move(partial, _file, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* only the hint after a crash is missing */ }
    }

    public void Clear() { try { File.Delete(_file); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }

    /// <summary>
    /// The test that never ended, once. Null when there is none, or when only Volt had been closed and nothing was found:
    /// that says nothing about the memory.
    /// </summary>
    /// <param name="keep">Leaves the note where it is until the caller has filed it and calls <see cref="Clear"/>.</param>
    public (MemoryNoteEntry Entry, bool PcWentDown)? Take(DateTime bootUtc, bool keep = false)
    {
        try
        {
            if (!File.Exists(_file)) return null;
            var entry = JsonSerializer.Deserialize<MemoryNoteEntry>(File.ReadAllText(_file));
            bool down = entry is not null && bootUtc > entry.SeenUtc.AddSeconds(-5);
            if (entry is null || !down && entry.Errors == 0) { Clear(); return null; }
            if (!keep) Clear();
            return (entry, down);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }
}
