using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Volt.Windows.Recovery;

/// <summary>Bytes of a volume. Only reading exists: nothing in this folder can change the drive that is searched.</summary>
public interface IBlockSource : IDisposable
{
    long Length { get; }
    /// <summary>
    /// Fills the buffer. Unreadable places become zeros and are counted in <see cref="BadBytes"/>. A drive that is gone is no
    /// unreadable place: that ends with a <see cref="DriveGoneException"/>.
    /// </summary>
    void Read(long offset, Span<byte> buffer);
    long BadBytes { get; }
}

/// <summary>The drive is no longer there: pulled out, or it has given up.</summary>
public sealed class DriveGoneException : IOException
{
    public DriveGoneException() : base("The drive is no longer connected.") { }
}

/// <summary>An image in memory, for tests.</summary>
public sealed class MemorySource(byte[] data) : IBlockSource
{
    public long Length => data.Length;
    public long BadBytes => 0;
    public void Read(long offset, Span<byte> buffer)
    {
        buffer.Clear();
        if (offset < 0 || offset >= data.Length) return;
        int n = (int)Math.Min(buffer.Length, data.Length - offset);
        data.AsSpan((int)offset, n).CopyTo(buffer);
    }
    public void Dispose() { }
}

/// <summary>An image file of a volume (not of a whole disk).</summary>
public sealed class ImageSource(string path) : IBlockSource
{
    private readonly SafeFileHandle _file = File.OpenHandle(path);
    /// <summary>Places a failing drive did not give when Volt made this copy; zeros stand there.</summary>
    private readonly (long From, long To)[] _holes = DriveImage.ReadMap(path)?.Holes.ToArray() ?? [];
    private long _bad;
    public long Length => RandomAccess.GetLength(_file);
    public long BadBytes => Interlocked.Read(ref _bad);
    public void Read(long offset, Span<byte> buffer)
    {
        foreach (var (from, to) in _holes) if (Math.Min(to, offset + buffer.Length) - Math.Max(from, offset) is > 0 and var lost) Interlocked.Add(ref _bad, lost);
        for (int done = 0; done < buffer.Length;)
        {
            int n = offset < 0 ? 0 : RandomAccess.Read(_file, buffer[done..], offset + done);
            if (n <= 0) { buffer[done..].Clear(); return; }
            done += n;
        }
    }
    public void Dispose() => _file.Dispose();
}

/// <summary>A mounted volume or a shadow copy, opened for reading only.</summary>
public sealed unsafe class VolumeSource : IBlockSource, ICopySource
{
    private const int Align = 4096;
    private readonly SafeFileHandle _handle;
    private readonly string _device;
    private readonly GentleReader _reader;

    /// <param name="device">"\\.\D:", "\\?\Volume{...}" or "\\?\GLOBALROOT\Device\HarddiskVolumeShadowCopy1"; no backslash at the end.</param>
    public VolumeSource(string device)
    {
        _device = device;
        _reader = new(Raw, Alive);
        // The kind of drive can be asked without the right to read. Opening for reading makes Windows empty its caches, which takes
        // more than a second on a full drive, so it is done once and at once in the right way.
        using (var ask = CreateFile(device, 0, 7, IntPtr.Zero, 3, 0, IntPtr.Zero)) Rotating = !ask.IsInvalid && Query(ask, 7) is { } told ? told != 0 : null;
        const uint overlapped = 0x40000000;
        // Many at the same time even when the kind is unknown: whether that is used is decided after measuring.
        Together = Rotating != true;
        _handle = CreateFile(device, 0x80000000, 7, IntPtr.Zero, 3, Together ? overlapped : 0, IntPtr.Zero);
        if (_handle.IsInvalid) { int error = Marshal.GetLastWin32Error(); _handle.Dispose(); throw new IOException($"The drive could not be opened (error {error})."); }
        if (TellLength() is not { } length)
        {
            int error = Marshal.GetLastWin32Error();
            _handle.Dispose();
            throw new IOException($"The drive did not tell its size (error {error}).");
        }
        Length = length;
        if (Rotating == false) Gap = 4 << 10;
        else if (Rotating is null) _single = Measured();
    }

    /// <summary>For many reads at the same time, on drives that gain from it. Ordinary handles do one after the other.</summary>
    private bool Together { get; }
    private readonly bool _single;

    /// <summary>Null when it cannot be asked any more: the drive is gone.</summary>
    private long? TellLength()
    {
        long length = 0;
        if (!Together) return DeviceIoControl(_handle, 0x0007405C, null, 0, &length, 8, out _, IntPtr.Zero) && length > 0 ? length : null;
        // A handle for many reads at the same time wants to be told where to report the end.
        using var done = new ManualResetEvent(false);
        var state = new NativeOverlapped { EventHandle = done.SafeWaitHandle.DangerousGetHandle() };
        bool ok = DeviceIoControl(_handle, 0x0007405C, null, 0, &length, 8, out _, (IntPtr)(&state));
        if (!ok && Marshal.GetLastWin32Error() == 997) ok = GetOverlappedResult(_handle, &state, out _, true);
        return ok && length > 0 ? length : null;
    }

    public long Length { get; }
    public long BadBytes => _reader.Zeros;
    /// <summary>Set while files are saved: damaged places are then taken apart as finely as possible.</summary>
    public bool Closely { get => _reader.Closely; set => _reader.Closely = value; }
    IReadOnlyList<(long From, long To)> ICopySource.Dead => _reader.Dead;
    IReadOnlyList<(long From, long To)> ICopySource.Skipped => _reader.Skipped;
    void ICopySource.Assume(IEnumerable<(long From, long To)> dead) => _reader.Assume(dead);
    IReadOnlyList<(long From, long To)> ICopySource.TakeBack() => _reader.TakeBack();
    void ICopySource.MakeSure() => _reader.MakeSure();
    /// <summary>How many reads at the same time make sense.</summary>
    public int Parallel => Together && !_single ? 16 : 1;

    /// <summary>True when Windows tells the drive which space is free: deleted data is then usually gone at once.</summary>
    public bool? Trim
    {
        get
        {
            using var ask = CreateFile(_device, 0, 7, IntPtr.Zero, 3, 0, IntPtr.Zero);
            return !ask.IsInvalid && Query(ask, 8) is { } b ? b != 0 : null;
        }
    }
    /// <summary>Null when the drive does not tell; usual for sticks and memory cards.</summary>
    public bool? Rotating { get; }

    /// <summary>
    /// It pays to read over a gap of this size instead of asking twice. Half a megabyte for a hard disk, whose heads have to
    /// move; an SSD is fastest with exact requests: on a SATA one reading over 24 KB took twice as long as over 4 KB.
    /// </summary>
    public int Gap { get; private set; } = 512 << 10;

    /// <summary>A dozen short reads all over the drive, and one long: heads need ten milliseconds for each, a stick less than two.</summary>
    /// <returns>True when it behaves like a hard disk, or when something went wrong: then the careful way is right.</returns>
    private bool Measured()
    {
        const int reads = 12, large = 4 << 20;
        if (Length < 64L << 20) return true;
        try
        {
            var times = new double[reads];
            var buffer = new byte[large];
            for (int i = 0; i < reads; i++)
            {
                // Not one after the other, so that no cache of the drive helps.
                long at = Length / (reads + 1) * (i * 5 % reads + 1) / Align * Align, began = System.Diagnostics.Stopwatch.GetTimestamp();
                if (RandomAccess.Read(_handle, buffer.AsSpan(0, Align), at) <= 0) return true;
                times[i] = System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds;
            }
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            int n = RandomAccess.Read(_handle, buffer, Length / 2 / Align * Align);
            (bool jumps, Gap) = Judge(times, n / Math.Max(0.01, System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds));
            return jumps;
        }
        catch (IOException) { return true; } // it may be failing; nothing more is tried
    }

    /// <param name="bytesPerMs">Speed of a long read.</param>
    internal static (bool Jumps, int Gap) Judge(double[] times, double bytesPerMs)
    {
        double usual = times.Order().ElementAt(times.Length / 2);
        // In the time of one request so much could have been read on.
        return usual > 4 ? (true, 512 << 10) : (false, (int)Math.Clamp(usual * bytesPerMs, 4 << 10, 128 << 10) / Align * Align);
    }

    private static byte? Query(SafeFileHandle device, uint property)
    {
        uint* query = stackalloc uint[3] { property, 0, 0 };
        byte* answer = stackalloc byte[12];
        return DeviceIoControl(device, 0x002D1400, query, 12, answer, 12, out uint got, IntPtr.Zero) && got >= 9 ? answer[8] : null;
    }

    public void Read(long offset, Span<byte> buffer)
    {
        if (buffer.IsEmpty) return;
        if (offset < 0 || offset >= Length) { buffer.Clear(); return; }
        // A volume can only be read in whole sectors.
        long from = offset / Align * Align, to = Math.Min(Length, (offset + buffer.Length + Align - 1) / Align * Align);
        if (from == offset && to - from == buffer.Length) { _reader.Read(from, buffer); return; }
        byte[] rented = System.Buffers.ArrayPool<byte>.Shared.Rent((int)(to - from));
        try
        {
            var all = rented.AsSpan(0, (int)(to - from));
            _reader.Read(from, all);
            var part = all[(int)(offset - from)..];
            int n = Math.Min(part.Length, buffer.Length);
            part[..n].CopyTo(buffer);
            buffer[n..].Clear();
        }
        finally { System.Buffers.ArrayPool<byte>.Shared.Return(rented); }
    }

    private void Raw(long offset, Span<byte> buffer)
    {
        for (int done = 0; done < buffer.Length;)
        {
            int n = RandomAccess.Read(_handle, buffer[done..], offset + done);
            if (n <= 0) { buffer[done..].Clear(); return; }
            done += n;
        }
    }

    private bool Alive() => TellLength() is not null;

    public void Dispose() => _handle.Dispose();

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, void* input, uint inputSize, void* output, uint outputSize, out uint returned, IntPtr overlapped);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetOverlappedResult(SafeFileHandle handle, NativeOverlapped* state, out uint bytes, [MarshalAs(UnmanagedType.Bool)] bool wait);
}

/// <summary>A piece of a file; Offset -1 = a hole that reads as zeros.</summary>
public readonly record struct Extent(long Offset, long Length);

/// <summary>A lost file as a stream over its pieces on the drive.</summary>
public sealed class ExtentStream(IBlockSource source, IReadOnlyList<Extent> extents, long length, long valid = long.MaxValue, int compressionUnit = 0) : Stream
{
    private long _position;
    private int _index;
    private long _indexStart;
    private byte[]? _unit;
    private long _unitNumber = -1;

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => length;
    public override long Position { get => _position; set => _position = value; }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        int n = (int)Math.Min(buffer.Length, Math.Max(0, length - _position));
        if (n == 0) return 0;
        buffer = buffer[..n];
        if (compressionUnit > 0) Compressed(_position, buffer);
        else Raw(_position, buffer);
        // Behind the valid length Windows shows zeros whatever the drive holds.
        if (_position + n > valid) buffer[(int)Math.Max(0, valid - _position)..].Clear();
        _position += n;
        return n;
    }

    private void Raw(long at, Span<byte> buffer)
    {
        if (at < _indexStart) (_index, _indexStart) = (0, 0);
        while (!buffer.IsEmpty)
        {
            while (_index < extents.Count && at >= _indexStart + extents[_index].Length) _indexStart += extents[_index++].Length;
            if (_index >= extents.Count) { buffer.Clear(); return; }
            var e = extents[_index];
            int n = (int)Math.Min(buffer.Length, _indexStart + e.Length - at);
            if (e.Offset < 0) buffer[..n].Clear(); else source.Read(e.Offset + (at - _indexStart), buffer[..n]);
            buffer = buffer[n..];
            at += n;
        }
    }

    private void Compressed(long at, Span<byte> buffer)
    {
        while (!buffer.IsEmpty)
        {
            long number = at / compressionUnit;
            if (number != _unitNumber) { _unit = Unit(number); _unitNumber = number; }
            int from = (int)(at % compressionUnit), n = Math.Min(buffer.Length, compressionUnit - from);
            _unit.AsSpan(from, n).CopyTo(buffer);
            buffer = buffer[n..];
            at += n;
        }
    }

    /// <summary>NTFS stores 16 clusters either as they are, not at all, or compressed with the rest left out.</summary>
    private byte[] Unit(long number)
    {
        long start = number * compressionUnit, end = start + compressionUnit, at = 0;
        var parts = new List<Extent>();
        bool hole = false;
        foreach (var e in extents)
        {
            long from = Math.Max(start, at), to = Math.Min(end, at + e.Length);
            if (from < to) { if (e.Offset < 0) hole = true; else parts.Add(new(e.Offset + (from - at), to - from)); }
            at += e.Length;
            if (at >= end) break;
        }
        var result = new byte[compressionUnit];
        if (parts.Count == 0) return result;
        var stored = new byte[parts.Sum(p => p.Length)];
        int done = 0;
        foreach (var p in parts) { source.Read(p.Offset, stored.AsSpan(done, (int)p.Length)); done += (int)p.Length; }
        if (!hole) { stored.AsSpan(0, Math.Min(stored.Length, result.Length)).CopyTo(result); return result; }
        if (RtlDecompressBuffer(2, result, result.Length, stored, stored.Length, out _) != 0) Array.Clear(result);
        return result;
    }

    public override long Seek(long offset, SeekOrigin origin) => _position = origin switch { SeekOrigin.Begin => offset, SeekOrigin.Current => _position + offset, _ => length + offset };
    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    [DllImport("ntdll.dll")]
    private static extern int RtlDecompressBuffer(ushort format, byte[] output, int outputSize, byte[] input, int inputSize, out int final);
}
