using System.IO.Compression;

namespace Volt.Storage;

/// <summary>One stored frame in whole microseconds, exactly as in the table; <see cref="None"/> stands for NULL.</summary>
internal readonly record struct RawFrame(long Offset, long Frame, long Gpu, long Latency, long Cpu)
{
    public const long None = long.MinValue;
}

/// <summary>
/// Frames without loss in about 7 instead of 41 bytes. Neighbouring frames are alike, so each column holds the differences,
/// and an offset only what the frame time does not already say.
/// </summary>
internal static class FramePacker
{
    private const byte Format = 1;

    public static byte[] Pack(IReadOnlyList<RawFrame> rows)
    {
        using var result = new MemoryStream();
        result.WriteByte(Format);
        using (var z = new BufferedStream(new DeflateStream(result, CompressionLevel.Optimal, leaveOpen: true), 1 << 16))
        {
            long at = 0;
            foreach (var r in rows) { Write(z, r.Offset - at - r.Frame); at = r.Offset; }
            Column(r => r.Frame);
            Column(r => r.Gpu);
            Column(r => r.Latency);
            Column(r => r.Cpu);

            void Column(Func<RawFrame, long> pick)
            {
                long last = 0;
                foreach (var r in rows)
                {
                    long now = pick(r);
                    if (now == RawFrame.None) { z.WriteByte(0); continue; }
                    Write(z, now - last, shift: 1);
                    last = now;
                }
            }
        }
        return result.ToArray();
    }

    public static RawFrame[] Unpack(byte[] data, int count)
    {
        if (data.Length == 0 || data[0] != Format) throw new InvalidDataException("Unknown form of packed frames.");
        using var z = new BufferedStream(new DeflateStream(new MemoryStream(data, 1, data.Length - 1), CompressionMode.Decompress), 1 << 16);
        var columns = new long[5][];
        for (int c = 0; c < 5; c++)
        {
            var values = columns[c] = new long[count];
            long last = 0;
            for (int i = 0; i < count; i++)
            {
                ulong raw = Read(z);
                if (c == 0) { values[i] = Signed(raw); continue; }
                values[i] = raw == 0 ? RawFrame.None : last += Signed(raw - 1);
            }
        }
        if (z.ReadByte() >= 0) throw new InvalidDataException("More packed frames than told.");
        var rows = new RawFrame[count];
        long at = 0;
        for (int i = 0; i < count; i++) rows[i] = new(at += columns[0][i] + columns[1][i], columns[1][i], columns[2][i], columns[3][i], columns[4][i]);
        return rows;
    }

    internal static long Signed(ulong v) => (long)(v >> 1) ^ -(long)(v & 1);

    internal static void Write(Stream s, long value, ulong shift = 0)
    {
        ulong v = ((ulong)value << 1 ^ (ulong)(value >> 63)) + shift;
        while (v >= 128) { s.WriteByte((byte)(v | 128)); v >>= 7; }
        s.WriteByte((byte)v);
    }

    internal static ulong Read(Stream s)
    {
        ulong v = 0;
        for (int shift = 0; shift < 64; shift += 7)
        {
            int b = s.ReadByte();
            if (b < 0) throw new InvalidDataException("Packed frames end too early.");
            v |= (ulong)(b & 127) << shift;
            if (b < 128) return v;
        }
        throw new InvalidDataException("Packed frames are damaged.");
    }
}
