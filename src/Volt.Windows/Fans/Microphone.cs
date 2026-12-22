using System.Runtime.InteropServices;

namespace Volt.Windows.Fans;

public sealed record MicrophoneInfo(int Id, string Name)
{
    /// <summary>Virtual cables carry the sound of programs, not of the room.</summary>
    public bool Virtual => new[] { "CABLE", "Voicemeeter", "Virtual", "Stereo Mix", "Стерео микшер", "Steam Streaming" }.Any(v => Name.Contains(v, StringComparison.OrdinalIgnoreCase));
    public override string ToString() => Name;
}

/// <summary>Short recordings into memory. Nothing is ever written to a drive.</summary>
public static unsafe class Microphone
{
    public const int Rate = 48000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)]
    private struct Caps { public ushort Manufacturer, Product; public uint Version; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; public uint Formats; public ushort Channels, Reserved; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Format { public ushort Tag, Channels; public uint Rate, BytesPerSecond; public ushort BlockAlign, Bits, Size; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Header { public IntPtr Data; public uint Length, Recorded; public IntPtr User; public uint Flags, Loops; public IntPtr Next, Reserved; }

    public static List<MicrophoneInfo> List()
    {
        var list = new List<MicrophoneInfo>();
        for (uint i = 0, n = waveInGetNumDevs(); i < n; i++)
            if (waveInGetDevCaps(i, out var caps, (uint)Marshal.SizeOf<Caps>()) == 0) list.Add(new((int)i, caps.Name));
        return list.OrderBy(m => m.Virtual).ToList();
    }

    public static float[] Record(int device, TimeSpan time, CancellationToken token)
    {
        int samples = (int)(Rate * time.TotalSeconds);
        var format = new Format { Tag = 1, Channels = 1, Rate = Rate, BytesPerSecond = Rate * 2, BlockAlign = 2, Bits = 16 };
        using var ready = new AutoResetEvent(false);
        void Check(uint result) { if (result != 0) throw new IOException($"The microphone could not be used (error {result})."); }
        Check(waveInOpen(out IntPtr input, (uint)device, ref format, ready.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, 0x50000));
        short* data = (short*)NativeMemory.AllocZeroed((nuint)samples, 2);
        var header = (Header*)NativeMemory.AllocZeroed((nuint)sizeof(Header));
        try
        {
            header->Data = (IntPtr)data;
            header->Length = (uint)samples * 2;
            ready.WaitOne(0); // the "opened" signal
            Check(waveInPrepareHeader(input, header, (uint)sizeof(Header)));
            Check(waveInAddBuffer(input, header, (uint)sizeof(Header)));
            Check(waveInStart(input));
            var limit = DateTime.UtcNow + time + TimeSpan.FromSeconds(3);
            while ((Volatile.Read(ref header->Flags) & 1) == 0)
            {
                token.ThrowIfCancellationRequested();
                if (DateTime.UtcNow > limit) throw new IOException("The microphone delivers no sound.");
                ready.WaitOne(100);
            }
            var result = new float[header->Recorded / 2];
            for (int i = 0; i < result.Length; i++) result[i] = data[i] / 32768f;
            // A muted microphone delivers exact zeros.
            if (result.AsSpan().IndexOfAnyExcept(0f) < 0) throw new IOException("The microphone is muted or access is blocked in the Windows privacy settings.");
            return result;
        }
        finally
        {
            waveInReset(input);
            waveInUnprepareHeader(input, header, (uint)sizeof(Header));
            waveInClose(input);
            NativeMemory.Clear(data, (nuint)samples * 2);
            NativeMemory.Free(data);
            NativeMemory.Free(header);
        }
    }

    [DllImport("winmm.dll")] private static extern uint waveInGetNumDevs();
    [DllImport("winmm.dll", EntryPoint = "waveInGetDevCapsW", CharSet = CharSet.Unicode)] private static extern uint waveInGetDevCaps(nuint id, out Caps caps, uint size);
    [DllImport("winmm.dll")] private static extern uint waveInOpen(out IntPtr input, uint id, ref Format format, IntPtr callback, IntPtr instance, uint flags);
    [DllImport("winmm.dll")] private static extern uint waveInPrepareHeader(IntPtr input, Header* header, uint size);
    [DllImport("winmm.dll")] private static extern uint waveInUnprepareHeader(IntPtr input, Header* header, uint size);
    [DllImport("winmm.dll")] private static extern uint waveInAddBuffer(IntPtr input, Header* header, uint size);
    [DllImport("winmm.dll")] private static extern uint waveInStart(IntPtr input);
    [DllImport("winmm.dll")] private static extern uint waveInReset(IntPtr input);
    [DllImport("winmm.dll")] private static extern uint waveInClose(IntPtr input);
}
