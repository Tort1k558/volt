using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Volt.Core.Analysis;

namespace Volt.Windows.Audio;

/// <summary>
/// Listens how loud the microphones are, because Windows shows no level of one that nobody uses. Only the loudest value is
/// kept: no sound is stored or sent. Runs only when the user asks.
/// </summary>
public static partial class SoundCheck
{
    private const int Capture = 1, Active = 1, Disabled = 2;

    public static MicState ListenToMicrophones(TimeSpan duration, CancellationToken token)
    {
        if (!ServiceRuns()) return new(false, "", [], [], []);
        if (ClosedBy() is { Length: > 0 } closed) return new(true, closed, [], [], []);
        var all = (IDevices)new DeviceEnumerator();
        string Default(int role) => all.GetDefaultAudioEndpoint(Capture, role, out var d) == 0 && d.GetId(out string id) == 0 ? id : "";
        string usual = Default(0), calls = Default(2);
        var inputs = new List<(MicInput Input, Ear? Ear)>();
        var listeners = new List<(string, string)>();
        try
        {
            foreach (var device in Devices(all, Active))
            {
                if (device.GetId(out string id) != 0) continue;
                double volume = 1;
                bool muted = false;
                if (Open<IVolume>(device) is { } v)
                {
                    if (v.GetMasterVolumeLevelScalar(out float level) == 0) volume = level;
                    if (v.GetMute(out bool quiet) == 0) muted = quiet;
                }
                foreach (string program in Users(device)) listeners.Add((program, id));
                var input = new MicInput(id, Text(device, 14), id == usual, id == calls, volume, muted, double.NaN);
                // Others are tried only when they are microphones, and never Bluetooth ones: headphones would switch to the sound of calls.
                bool chosen = input.IsDefault || input.ForCalls;
                if (!chosen && (!IsMicrophone(device) || Text(device, 24).StartsWith("BTH", StringComparison.OrdinalIgnoreCase))) { inputs.Add((input, null)); continue; }
                int error = Ear.Open(device, out var ear);
                inputs.Add((input with { Refused = Reason(error) }, ear));
            }
            for (var clock = Stopwatch.StartNew(); clock.Elapsed < duration && !token.IsCancellationRequested; Thread.Sleep(20))
                foreach (var (_, ear) in inputs) ear?.Listen(count: clock.Elapsed > Settle);
            token.ThrowIfCancellationRequested();
            return new(true, "", inputs.Select(i => i.Ear is null ? i.Input : i.Input with { Level = i.Ear.Level, Refused = i.Ear.Broken ? "failed" : i.Input.Refused }).ToList(),
                Devices(all, Disabled).Where(IsMicrophone).Select(d => Text(d, 14)).Where(n => n.Length > 0).ToList(), listeners.Distinct().ToList());
        }
        finally { foreach (var (_, ear) in inputs) ear?.Dispose(); }
    }

    /// <summary>Many microphones click when they are switched on.</summary>
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(400);

    /// <summary>The three switches under Privacy, Microphone, from the outermost to the one for ordinary programs.</summary>
    private static string ClosedBy()
    {
        const string key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone";
        static string? Read(RegistryKey root, string path)
        {
            try { using var k = root.OpenSubKey(path); return k?.GetValue("Value") as string; }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return null; }
        }
        return ClosedBy(Read(Registry.LocalMachine, key), Read(Registry.CurrentUser, key), Read(Registry.CurrentUser, key + @"\NonPackaged"));
    }

    /// <summary>A value that is missing or unknown closes nothing.</summary>
    internal static string ClosedBy(string? device, string? apps, string? desktop) => device == "Deny" ? "device" : apps == "Deny" ? "apps" : desktop == "Deny" ? "desktop" : "";

    internal static string Reason(int error) => unchecked((uint)error) switch
    {
        0 => "",
        0x80070005 => "denied",
        0x8889000A => "busy", // another program has it for itself alone
        _ => "failed",
    };

    private static List<IDevice> Devices(IDevices all, int state)
    {
        var found = new List<IDevice>();
        if (all.EnumAudioEndpoints(Capture, state, out var list) != 0 || list.GetCount(out int count) != 0) return found;
        for (int i = 0; i < count; i++) if (list.Item(i, out var device) == 0) found.Add(device);
        return found;
    }

    private static IEnumerable<string> Users(IDevice device)
    {
        if (Open<ISessions>(device) is not { } manager || manager.GetSessionEnumerator(out var sessions) != 0 || sessions.GetCount(out int n) != 0) yield break;
        for (int k = 0; k < n; k++)
        {
            if (sessions.GetSession(k, out var session) != 0 || session.GetState(out int state) != 0 || state != 1 || session.GetProcessId(out int process) < 0 || process == 0 || process == Environment.ProcessId) continue;
            string name;
            try { using var p = Process.GetProcessById(process); name = p.ProcessName; } catch (Exception) { continue; } // it has just ended
            if (!name.Equals("svchost", StringComparison.OrdinalIgnoreCase)) yield return name;
        }
    }

    /// <summary>A microphone, a headset or a handset. "Stereo mix" and line inputs are switched off on most PCs, and nobody misses them.</summary>
    private static bool IsMicrophone(IDevice device)
    {
        if (device.OpenPropertyStore(0, out var store) != 0) return false;
        var key = new PropertyKey { Format = new("1DA5D803-D492-4EDD-8C23-E0C0FFEE7F0E"), Number = 0 };
        if (store.GetValue(ref key, out var value) != 0) return false;
        try { return value.Kind == 19 && (int)value.Pointer is 4 or 5 or 6; }
        finally { PropVariantClear(ref value); }
    }

    /// <summary>One opened microphone.</summary>
    private sealed unsafe class Ear : IDisposable
    {
        private readonly IClient _client;
        private readonly ICapture _capture;
        private readonly int _channels;
        private float _low = float.MaxValue, _high = float.MinValue;

        private Ear(IClient client, ICapture capture, int channels) => (_client, _capture, _channels) = (client, capture, channels);

        /// <summary>Half of the way between the lowest and the highest value: some cheap microphones hum around a point beside zero.</summary>
        public double Level => _high >= _low ? (_high - _low) / 2.0 : 0;
        /// <summary>Unplugged while it was listened to.</summary>
        public bool Broken { get; private set; }

        public static int Open(IDevice device, out Ear? ear)
        {
            ear = null;
            var id = typeof(IClient).GUID;
            int error = device.Activate(ref id, 23, IntPtr.Zero, out object o);
            if (error != 0) return error;
            var client = (IClient)o;
            if ((error = client.GetMixFormat(out IntPtr format)) != 0) return error;
            try
            {
                // Windows mixes in 32-bit floating point; the format says so itself or, in the long form, by its first number.
                int tag = (ushort)Marshal.ReadInt16(format), channels = Marshal.ReadInt16(format, 2), bits = Marshal.ReadInt16(format, 14);
                if (bits != 32 || !(tag == 3 || tag == 0xFFFE && Marshal.ReadInt32(format, 24) == 3)) return -1;
                if ((error = client.Initialize(0, 0, 5_000_000, 0, format, IntPtr.Zero)) != 0) return error;
                var service = typeof(ICapture).GUID;
                if ((error = client.GetService(ref service, out object c)) != 0) return error;
                if ((error = client.Start()) != 0) return error;
                ear = new(client, (ICapture)c, channels);
                return 0;
            }
            finally { Marshal.FreeCoTaskMem(format); }
        }

        public void Listen(bool count)
        {
            while (!Broken)
            {
                int error = _capture.GetBuffer(out float* data, out int frames, out int flags, out _, out _);
                if (error < 0) { Broken = true; return; }
                if (error != 0 || frames == 0) return; // nothing new yet
                if (count)
                {
                    if ((flags & 2) != 0) { _low = Math.Min(_low, 0); _high = Math.Max(_high, 0); } // marked as silence, the buffer is not filled
                    else foreach (float v in new ReadOnlySpan<float>(data, frames * _channels)) { if (v < _low) _low = v; if (v > _high) _high = v; }
                }
                _capture.ReleaseBuffer(frames);
            }
        }

        public void Dispose()
        {
            _client.Stop();
            // At once and not at the next clean-up: until then Windows shows that Volt uses the microphone.
            Marshal.FinalReleaseComObject(_capture);
            Marshal.FinalReleaseComObject(_client);
        }
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IClient
    {
        [PreserveSig] int Initialize(int mode, int flags, long buffer, long period, IntPtr format, IntPtr session);
        [PreserveSig] int GetBufferSize(out int frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out int frames);
        [PreserveSig] int IsFormatSupported(int mode, IntPtr format, out IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long usual, out long least);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private unsafe interface ICapture
    {
        [PreserveSig] int GetBuffer(out float* data, out int frames, out int flags, out long position, out long time);
        [PreserveSig] int ReleaseBuffer(int frames);
        [PreserveSig] int GetNextPacketSize(out int frames);
    }
}
