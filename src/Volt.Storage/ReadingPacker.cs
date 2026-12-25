using System.IO.Compression;

namespace Volt.Storage;

/// <summary>One stored reading, exactly as in the table; a NULL has no value.</summary>
internal readonly record struct RawReading(int Seq, double? Value, int Status);

/// <summary>
/// All readings of one sensor without loss. Values are kept as what they are: hundredths, single precision (most sensors) or
/// double precision, whichever holds every one of them exactly, and then only the differences.
/// </summary>
internal static class ReadingPacker
{
    private const byte Hundredths = 1, Single = 2, Double = 3;

    private static long Code(byte form, double v) => form switch
    {
        Hundredths => (long)Math.Round(v * 100), Single => BitConverter.SingleToInt32Bits((float)v), _ => BitConverter.DoubleToInt64Bits(v),
    };
    private static double Value(byte form, long code) => form switch
    {
        Hundredths => code / 100.0, Single => BitConverter.Int32BitsToSingle((int)code), _ => BitConverter.Int64BitsToDouble(code),
    };
    private static bool Same(double a, double b) => BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b);

    public static byte[] Pack(IReadOnlyList<RawReading> rows)
    {
        byte form = new[] { Hundredths, Single, Double }.First(f => f == Double || rows.All(r => r.Value is not { } v || Math.Abs(v) < 1e12 && Same(Value(f, Code(f, v)), v)));
        using var result = new MemoryStream();
        result.WriteByte(form);
        using (var z = new BufferedStream(new DeflateStream(result, CompressionLevel.Optimal, leaveOpen: true), 1 << 14))
        {
            long last = -1;
            foreach (var r in rows) { FramePacker.Write(z, r.Seq - last - 1); last = r.Seq; }
            foreach (var r in rows) FramePacker.Write(z, r.Value is null ? r.Status * 2L + 1 : r.Status * 2L);
            last = 0;
            foreach (var r in rows)
                if (r.Value is { } v) { long now = Code(form, v); FramePacker.Write(z, unchecked(now - last)); last = now; }
        }
        return result.ToArray();
    }

    public static RawReading[] Unpack(byte[] data, int count)
    {
        if (data.Length == 0 || data[0] is not (Hundredths or Single or Double)) throw new InvalidDataException("Unknown form of packed readings.");
        byte form = data[0];
        using var z = new BufferedStream(new DeflateStream(new MemoryStream(data, 1, data.Length - 1), CompressionMode.Decompress), 1 << 14);
        long Next() => FramePacker.Signed(FramePacker.Read(z));
        var seq = new int[count];
        var kind = new long[count];
        long last = -1;
        for (int i = 0; i < count; i++) seq[i] = (int)(last += Next() + 1);
        for (int i = 0; i < count; i++) kind[i] = Next();
        var rows = new RawReading[count];
        last = 0;
        for (int i = 0; i < count; i++) rows[i] = new(seq[i], (kind[i] & 1) != 0 ? null : Value(form, last = unchecked(last + Next())), (int)(kind[i] >> 1));
        if (z.ReadByte() >= 0) throw new InvalidDataException("More packed readings than told.");
        return rows;
    }
}
