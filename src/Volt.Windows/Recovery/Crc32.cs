namespace Volt.Windows.Recovery;

/// <summary>The checksum of PNG and ZIP.</summary>
internal sealed class Crc32
{
    private static readonly uint[] Table = Enumerable.Range(0, 256).Select(i =>
    {
        uint c = (uint)i;
        for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();
    private uint _value = uint.MaxValue;

    public void Append(ReadOnlySpan<byte> data) { foreach (byte b in data) _value = Table[(byte)(_value ^ b)] ^ (_value >> 8); }
    public uint GetCurrentHashAsUInt32() => ~_value;
}
