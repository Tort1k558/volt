using System.Diagnostics;
using System.Runtime.InteropServices;
using Volt.Core.Analysis;

namespace Volt.Windows.Audio;

/// <summary>Looks where sound goes: outputs, programs and their levels. Only listens to the meters of Windows; records and changes nothing.</summary>
public static partial class SoundCheck
{
    public static SoundState Look(TimeSpan duration)
    {
        if (!ServiceRuns()) return new(false, [], []);
        var outputs = new List<(string Id, string Name, bool Default, bool Virtual, double Volume, bool Muted, IMeter Meter, bool Bluetooth, bool Usb)>();
        var streams = new List<(string Program, string Output, double Volume, bool Muted, IMeter Meter)>();
        var all = (IDevices)new DeviceEnumerator();
        string main = all.GetDefaultAudioEndpoint(0, 0, out var d) == 0 && d.GetId(out string id) == 0 ? id : "";
        if (all.EnumAudioEndpoints(0, 1, out var list) != 0 || list.GetCount(out int count) != 0) return new(true, [], []) { Broken = Broken() };
        IDevice? usual = null;
        var displays = new HashSet<string>();
        for (int i = 0; i < count; i++)
        {
            if (list.Item(i, out var device) != 0 || device.GetId(out string own) != 0 || Open<IVolume>(device) is not { } volume || Open<IMeter>(device) is not { } meter) continue;
            volume.GetMasterVolumeLevelScalar(out float level);
            volume.GetMute(out bool muted);
            if (own == main) usual = device;
            if (FormOf(device) == 9) displays.Add(own);
            // Virtual outputs hang on no bus: their "enumerator" is ROOT or SWD.
            string bus = Text(device, 24);
            outputs.Add((own, Text(device, 14), own == main, bus is "ROOT" or "SWD", level, muted, meter, bus.StartsWith("BTH", StringComparison.OrdinalIgnoreCase), bus.StartsWith("USB", StringComparison.OrdinalIgnoreCase)));
            if (Open<ISessions>(device) is not { } manager || manager.GetSessionEnumerator(out var sessions) != 0 || sessions.GetCount(out int n) != 0) continue;
            for (int k = 0; k < n; k++)
            {
                if (sessions.GetSession(k, out var session) != 0 || session.GetState(out int state) != 0 || state != 1 || session.GetProcessId(out int process) < 0 || process == 0) continue;
                ((ISimpleVolume)session).GetMasterVolume(out float share);
                ((ISimpleVolume)session).GetMute(out bool quiet);
                string name;
                try { using var p = Process.GetProcessById(process); name = p.ProcessName; } catch (Exception) { continue; } // it has just ended
                if (name.Equals("svchost", StringComparison.OrdinalIgnoreCase)) continue; // Windows passing sound on; nobody could close or set it
                streams.Add((name, own, share, quiet, (IMeter)session));
            }
        }
        var (loud, sent) = (new double[outputs.Count], new double[streams.Count]);
        for (var clock = Stopwatch.StartNew(); clock.Elapsed < duration; Thread.Sleep(25))
        {
            for (int i = 0; i < loud.Length; i++) if (outputs[i].Meter.GetPeakValue(out float v) == 0) loud[i] = Math.Max(loud[i], v);
            for (int i = 0; i < sent.Length; i++) if (streams[i].Meter.GetPeakValue(out float v) == 0) sent[i] = Math.Max(sent[i], v);
        }
        return new(true, outputs.Select((o, i) => new SoundOutput(o.Id, o.Name, o.Default, o.Virtual, o.Volume, o.Muted, loud[i]) { Bluetooth = o.Bluetooth, Usb = o.Usb, Display = displays.Contains(o.Id) }).ToList(),
            streams.Select((s, i) => new SoundStream(s.Program, s.Output, s.Volume, s.Muted, sent[i])).ToList()) 
        {
            Broken = Broken(), HeadsetUser = HeadsetUser(all), SwitchedOff = Missing(all, 2), Unplugged = Missing(all, 8),
            // Only when nothing is heard there, and never Bluetooth: opening it would switch the headphones on.
            Taken = usual is not null && !outputs.Where((o, i) => o.Default && (loud[i] >= SoundReport.Audible || o.Bluetooth)).Any() && IsTaken(usual),
        };
    }

    /// <summary>Names of speakers, headphones and headsets in a state: 2 = switched off, 8 = nothing plugged in. Line, digital and monitor outputs are off on many PCs, and nobody misses them.</summary>
    private static List<string> Missing(IDevices all, int state)
    {
        var found = new List<string>();
        if (all.EnumAudioEndpoints(0, state, out var list) != 0 || list.GetCount(out int count) != 0) return found;
        for (int i = 0; i < count; i++) if (list.Item(i, out var device) == 0 && FormOf(device) is (1 or 3 or 5) && Text(device, 14) is { Length: > 0 } name) found.Add(name);
        return found;
    }

    /// <summary>Asks for the output the way every program does, without playing anything. Refused as "in use" means that a program has it for itself alone.</summary>
    private static bool IsTaken(IDevice device)
    {
        if (Open<IClient>(device) is not { } client) return false;
        try
        {
            if (client.GetMixFormat(out IntPtr format) is var error && error != 0) return Reason(error) == "busy";
            try { return Reason(client.Initialize(0, 0, 1_000_000, 0, format, IntPtr.Zero)) == "busy"; }
            finally { Marshal.FreeCoTaskMem(format); }
        }
        finally { Marshal.FinalReleaseComObject(client); }
    }

    /// <summary>1 = speakers, 3 = headphones, 4 = microphone, 5 = headset, 6 = handset, 9 = monitor; 0 when unknown.</summary>
    private static int FormOf(IDevice device)
    {
        if (device.OpenPropertyStore(0, out var store) != 0) return 0;
        var key = new PropertyKey { Format = new("1DA5D803-D492-4EDD-8C23-E0C0FFEE7F0E"), Number = 0 };
        if (store.GetValue(ref key, out var value) != 0) return 0;
        try { return value.Kind == 19 ? (int)value.Pointer : 0; }
        finally { PropVariantClear(ref value); }
    }

    /// <summary>Sound devices with an error. One that the user has switched off (22) or that is not plugged in (45) has none.</summary>
    private static List<string> Broken()
    {
        try
        {
            var found = new List<string>();
            using var search = new System.Management.ManagementObjectSearcher("SELECT Name, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE PNPClass='MEDIA' AND ConfigManagerErrorCode<>0");
            using var all = search.Get();
            foreach (System.Management.ManagementBaseObject o in all) using (o) if (Convert.ToInt32(o["ConfigManagerErrorCode"] ?? 0) is not (0 or 22 or 45) && o["Name"] is string { Length: > 0 } name) found.Add(name);
            return found;
        }
        catch (Exception ex) when (ex is System.Management.ManagementException or COMException) { return []; }
    }

    /// <summary>The telephone side of Bluetooth has a bus of its own, and only while a program listens there the sound gets bad.</summary>
    private static string HeadsetUser(IDevices all)
    {
        if (all.EnumAudioEndpoints(1, 1, out var list) != 0 || list.GetCount(out int count) != 0) return "";
        for (int i = 0; i < count; i++)
        {
            if (list.Item(i, out var device) != 0 || !Text(device, 24).Equals("BTHHFENUM", StringComparison.OrdinalIgnoreCase)) continue;
            if (Open<ISessions>(device) is not { } manager || manager.GetSessionEnumerator(out var sessions) != 0 || sessions.GetCount(out int n) != 0) continue;
            for (int k = 0; k < n; k++)
            {
                if (sessions.GetSession(k, out var session) != 0 || session.GetState(out int state) != 0 || state != 1 || session.GetProcessId(out int process) < 0 || process == 0) continue;
                try { using var p = Process.GetProcessById(process); if (!p.ProcessName.Equals("svchost", StringComparison.OrdinalIgnoreCase)) return p.ProcessName; } catch (Exception) { /* it has just ended */ }
            }
        }
        return "";
    }

    private static bool ServiceRuns()
    {
        IntPtr manager = OpenSCManager(null, null, 1);
        if (manager == IntPtr.Zero) return true; // unknown is no reason to blame it
        try
        {
            IntPtr service = OpenService(manager, "Audiosrv", 4);
            if (service == IntPtr.Zero) return true;
            try { return !QueryServiceStatus(service, out var status) || status.State == 4; }
            finally { CloseServiceHandle(service); }
        }
        finally { CloseServiceHandle(manager); }
    }

    private static T? Open<T>(IDevice device) where T : class
    {
        var id = typeof(T).GUID;
        return device.Activate(ref id, 23, IntPtr.Zero, out object o) == 0 ? o as T : null;
    }

    /// <summary>A text property of the device: 14 = name, 24 = bus.</summary>
    private static string Text(IDevice device, int number)
    {
        if (device.OpenPropertyStore(0, out var store) != 0) return "";
        var key = new PropertyKey { Format = new("A45C254E-DF1C-4EFD-8020-67D146A850E0"), Number = number };
        if (store.GetValue(ref key, out var value) != 0) return "";
        try { return value.Kind == 31 ? Marshal.PtrToStringUni(value.Pointer) ?? "" : ""; }
        finally { PropVariantClear(ref value); }
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] private class DeviceEnumerator;
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevices
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int states, out IDeviceList list);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDevice device);
    }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDeviceList
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int Item(int index, out IDevice device);
    }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevice
    {
        [PreserveSig] int Activate(ref Guid id, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
        [PreserveSig] int OpenPropertyStore(int access, out IProperties store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }
    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IProperties
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetAt(int index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropertyValue value);
    }
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IVolume
    {
        [PreserveSig] int Register(IntPtr callback);
        [PreserveSig] int Unregister(IntPtr callback);
        [PreserveSig] int GetChannelCount(out int count);
        [PreserveSig] int SetMasterVolumeLevel(float level, IntPtr context);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, IntPtr context);
        [PreserveSig] int GetMasterVolumeLevel(out float level);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(int channel, float level, IntPtr context);
        [PreserveSig] int SetChannelVolumeLevelScalar(int channel, float level, IntPtr context);
        [PreserveSig] int GetChannelVolumeLevel(int channel, out float level);
        [PreserveSig] int GetChannelVolumeLevelScalar(int channel, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, IntPtr context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMeter { [PreserveSig] int GetPeakValue(out float peak); }
    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISessions
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr id, int flags, out IntPtr control);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr id, int flags, out IntPtr volume);
        [PreserveSig] int GetSessionEnumerator(out ISessionList list);
    }
    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISessionList
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, out ISession session);
    }
    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISession
    {
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName(out IntPtr name);
        [PreserveSig] int SetDisplayName(IntPtr name, IntPtr context);
        [PreserveSig] int GetIconPath(out IntPtr path);
        [PreserveSig] int SetIconPath(IntPtr path, IntPtr context);
        [PreserveSig] int GetGroupingParam(out Guid group);
        [PreserveSig] int SetGroupingParam(IntPtr group, IntPtr context);
        [PreserveSig] int Register(IntPtr callback);
        [PreserveSig] int Unregister(IntPtr callback);
        [PreserveSig] int GetSessionIdentifier(out IntPtr id);
        [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr id);
        [PreserveSig] int GetProcessId(out int process);
    }
    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISimpleVolume
    {
        [PreserveSig] int SetMasterVolume(float level, IntPtr context);
        [PreserveSig] int GetMasterVolume(out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, IntPtr context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
    [StructLayout(LayoutKind.Sequential)] private struct PropertyKey { public Guid Format; public int Number; }
    [StructLayout(LayoutKind.Sequential)] private struct PropertyValue { public ushort Kind; private readonly ushort _a, _b, _c; public IntPtr Pointer; private readonly IntPtr _d; }
    [StructLayout(LayoutKind.Sequential)] private struct ServiceStatus { public int Type, State, Accepted, ExitCode, SpecificCode, CheckPoint, WaitHint; }

    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PropertyValue value);
    [DllImport("advapi32.dll", EntryPoint = "OpenSCManagerW", CharSet = CharSet.Unicode)] private static extern IntPtr OpenSCManager(string? machine, string? database, uint access);
    [DllImport("advapi32.dll", EntryPoint = "OpenServiceW", CharSet = CharSet.Unicode)] private static extern IntPtr OpenService(IntPtr manager, string name, uint access);
    [DllImport("advapi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool QueryServiceStatus(IntPtr service, out ServiceStatus status);
    [DllImport("advapi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CloseServiceHandle(IntPtr handle);
}
