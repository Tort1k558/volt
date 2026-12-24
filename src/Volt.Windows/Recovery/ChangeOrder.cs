using System.Buffers.Binary;

namespace Volt.Windows.Recovery;

/// <summary>How well the time of a deletion is known.</summary>
public enum DeletionTime : byte
{
    /// <summary>To the minute: written down by the recycle bin, or something else changed on the drive right before and after.</summary>
    Minute,
    /// <summary>To the day.</summary>
    Day,
    /// <summary>Only that it was not before: nothing changed on the drive for a long time around it.</summary>
    NotBefore,
}

/// <summary>
/// NTFS does not write down when a file was deleted. But every record of its table carries the number of its last change,
/// which only grows, and for a deleted file that change is the deletion. Records also carry the time their description last
/// changed. So a deletion is not older than the newest such time among all records with a smaller number. Measured against
/// the change journal of Windows (tools/dev/deletion-time.py): 99.9 % within 10 seconds on a drive in use, never too late.
/// </summary>
internal sealed class ChangeOrder
{
    private const int Portion = 400_000;
    private const long Step = 10 * TimeSpan.TicksPerSecond;
    private readonly List<(long Number, long Time)> _seen = [];
    private readonly long _now;
    private bool _sorted;

    /// <param name="nowFileTime">Later times come from a clock that was wrong; one of them would spoil everything after it.</param>
    public ChangeOrder(long nowFileTime) => _now = nowFileTime;

    public void Add(ReadOnlySpan<byte> record)
    {
        long number = BinaryPrimitives.ReadInt64LittleEndian(record[8..]);
        int at = BinaryPrimitives.ReadUInt16LittleEndian(record[20..]);
        // The times stand in the first attribute, of kind 0x10.
        if (number <= 0 || at + 24 > record.Length || BinaryPrimitives.ReadUInt32LittleEndian(record[at..]) != 0x10) return;
        at += BinaryPrimitives.ReadUInt16LittleEndian(record[(at + 20)..]);
        if (at + 24 <= record.Length) Add(number, BinaryPrimitives.ReadInt64LittleEndian(record[(at + 16)..]));
    }

    public void Add(long number, long time)
    {
        if (time <= 0 || time > _now) return;
        _seen.Add((number, time));
        _sorted = false;
        if (_seen.Count >= _limit) { Thin(); _limit = _seen.Count + Portion; }
    }
    private int _limit = Portion;

    /// <summary>Keeps only the places where the newest time so far moves on. Ten million records leave some ten thousand.</summary>
    private void Thin()
    {
        _seen.Sort();
        int kept = 0;
        long newest = long.MinValue / 2;
        for (int i = 0; i < _seen.Count; i++) if (_seen[i].Time >= newest + Step) { newest = _seen[i].Time; _seen[kept++] = _seen[i]; }
        _seen.RemoveRange(kept, _seen.Count - kept);
        _sorted = true;
    }

    /// <summary>When the change with this number happened: not before the first time, and usually before the second.</summary>
    public (long From, long To)? At(long number)
    {
        if (!_sorted) Thin();
        int low = 0, high = _seen.Count;
        while (low < high) { int middle = (low + high) / 2; if (_seen[middle].Number <= number) low = middle + 1; else high = middle; }
        return low == 0 ? null : (_seen[low - 1].Time, low < _seen.Count ? _seen[low].Time : _now);
    }

    internal static DeletionTime Precision(long from, long to) => to - from <= 10 * TimeSpan.TicksPerMinute ? DeletionTime.Minute : to - from <= TimeSpan.TicksPerDay ? DeletionTime.Day : DeletionTime.NotBefore;
}
