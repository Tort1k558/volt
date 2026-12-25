namespace Volt.Windows.Recovery;

/// <summary>
/// Reads a long stretch of a drive in portions while the ones before are still being worked on. Otherwise drive and processor
/// wait for each other in turns, and an SSD never gets more than one request at a time.
/// </summary>
internal sealed class ReadAhead : IDisposable
{
    private readonly Func<Stream> _open;
    private readonly long _length;
    private readonly int _portion;
    private readonly Queue<(Task Read, byte[] Buffer, int Bytes)> _coming = new();
    private readonly Stack<byte[]> _spare = new();
    private readonly int _depth;
    private byte[]? _given;
    private long _next;

    /// <param name="open">A stream of its own for each request; they are read at the same time.</param>
    /// <param name="depth">Requests at the same time. One keeps the order a hard disk needs.</param>
    public ReadAhead(Func<Stream> open, long length, int portion, int depth) => (_open, _length, _portion, _depth) = (open, length, portion, Math.Max(1, depth));

    /// <summary>The next portion, in order; empty at the end. It is valid until the next call.</summary>
    public ReadOnlyMemory<byte> Next()
    {
        if (_given is not null) { _spare.Push(_given); _given = null; }
        while (_coming.Count < _depth && _next < _length) Request();
        if (!_coming.TryDequeue(out var first)) return default;
        first.Read.GetAwaiter().GetResult(); // with its own exception: the drive may be gone
        _given = first.Buffer;
        // Its place is taken at once, so that the drive works while this one is looked through.
        if (_next < _length) Request();
        return first.Buffer.AsMemory(0, first.Bytes);
    }

    private void Request()
    {
        long at = _next;
        int bytes = (int)Math.Min(_portion, _length - at);
        byte[] buffer = _spare.Count > 0 ? _spare.Pop() : new byte[_portion];
        _next += bytes;
        _coming.Enqueue((Task.Run(() => { using var stream = _open(); stream.Position = at; stream.ReadExactly(buffer, 0, bytes); }), buffer, bytes));
    }

    /// <summary>Nobody may still be reading when the drive is closed.</summary>
    public void Dispose()
    {
        foreach (var (read, _, _) in _coming) try { read.Wait(); } catch (AggregateException) { /* no longer of interest */ }
        _coming.Clear();
    }
}
