using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

namespace Volt.Windows.Recovery;

/// <param name="FilePath">The file the tab was opened from; "" when it was never saved.</param>
/// <param name="Unsaved">Holds something that is in no file.</param>
public sealed record NotepadText(string FilePath, string Text, bool Unsaved);

/// <summary>
/// What Notepad of Windows 11 keeps of an open tab. Microsoft has not described these files; the layout is known from the research of
/// ogmini (github.com/ogmini/Notepad-State-Library). Every part carries a checksum, so what is not understood is left out and
/// never shown wrongly.
/// </summary>
public static class NotepadTab
{
    private const int Largest = 64 << 20;

    public static NotepadText? Read(Stream file)
    {
        if (file.Length is < 9 or > Largest) return null;
        var data = new byte[file.Length];
        file.ReadExactly(data);
        return Parse(data);
    }

    public static NotepadText? Parse(ReadOnlySpan<byte> data)
    {
        int at = 3;
        // "NP", then the number of the version of this file; the kinds above 1 only note the size of another file.
        if (data.Length < 9 || data[0] != 'N' || data[1] != 'P' || data[2] != 0 || !Number(data, ref at, out int kind) || kind > 1) return null;
        string path = "";
        if (kind == 1)
        {
            if (!Text(data, ref at, out path) || !Number(data, ref at, out _) || !Skip(data, ref at, 2) || !Long(data, ref at) || !Skip(data, ref at, 32 + 2)) return null;
        }
        else if (!Skip(data, ref at, 1)) return null;
        if (!Number(data, ref at, out _) || !Number(data, ref at, out _) || !Skip(data, ref at, 3) || !Number(data, ref at, out int more) || !Skip(data, ref at, more)) return null;
        if (!Text(data, ref at, out string text) || !Skip(data, ref at, 1)) return null;
        bool unsaved = data[at - 1] != 0;
        if (!Sound(data, 3, ref at)) return null;

        // While the tab is open, every change is added at the end: where, how many letters go, and which ones come.
        var letters = new List<char>(text);
        while (at < data.Length)
        {
            int begin = at;
            if (!Number(data, ref at, out int place) || !Number(data, ref at, out int gone) || !Text(data, ref at, out string added) || !Sound(data, begin, ref at)) break;
            if (place > letters.Count || gone > letters.Count - place) break;
            letters.RemoveRange(place, gone);
            letters.InsertRange(place, added);
            unsaved = true;
        }
        return new(path, new string(CollectionsMarshal.AsSpan(letters)), unsaved);
    }

    private static bool Skip(ReadOnlySpan<byte> data, ref int at, int count) { if (count < 0 || count > data.Length - at) return false; at += count; return true; }

    private static bool Number(ReadOnlySpan<byte> data, ref int at, out int value)
    {
        long sum = 0;
        value = 0;
        for (int shift = 0; shift < 35 && at < data.Length; shift += 7)
        {
            byte b = data[at++];
            sum |= (long)(b & 0x7F) << shift;
            if (b < 0x80) { value = (int)Math.Min(sum, int.MaxValue); return sum <= int.MaxValue; }
        }
        return false;
    }

    /// <summary>A time takes more room than an ordinary number, and nobody needs it here.</summary>
    private static bool Long(ReadOnlySpan<byte> data, ref int at)
    {
        for (int n = 0; n < 10 && at < data.Length; n++) if (data[at++] < 0x80) return true;
        return false;
    }

    private static bool Text(ReadOnlySpan<byte> data, ref int at, out string text)
    {
        text = "";
        if (!Number(data, ref at, out int length) || length > (data.Length - at) / 2) return false;
        text = Encoding.Unicode.GetString(data.Slice(at, length * 2));
        at += length * 2;
        return true;
    }

    private static bool Sound(ReadOnlySpan<byte> data, int from, ref int at)
    {
        if (data.Length - at < 4) return false;
        var sum = new Crc32();
        sum.Append(data[from..at]);
        at += 4;
        return sum.GetCurrentHashAsUInt32() == BinaryPrimitives.ReadUInt32BigEndian(data[(at - 4)..]);
    }
}
