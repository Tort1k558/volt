using Volt.Core.Localization;
using System.Management;
using Microsoft.Win32;

namespace Volt.Windows.Inventory;

public sealed partial class HardwareDetails
{
    private void Monitors()
    {
        const string scope = @"\\.\root\wmi";
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var modes = new Dictionary<string, (long Width, long Height)>(StringComparer.OrdinalIgnoreCase);
        static string Decode(object? v) => v is ushort[] data
            ? new string(data.TakeWhile(x => x != 0).Select(x => (char)x).ToArray()).Trim() : "";
        Query("SELECT InstanceName, ManufacturerName, UserFriendlyName FROM WmiMonitorID WHERE Active=TRUE", o =>
        {
            string model = $"{Decode(o["ManufacturerName"])} {Decode(o["UserFriendlyName"])}".Trim();
            if (model.Length > 0) names[Text(o, "InstanceName")] = model;
        }, scope);
        Query("SELECT InstanceName, PreferredMonitorSourceModeIndex, MonitorSourceModes FROM WmiMonitorListedSupportedSourceModes WHERE Active=TRUE", o =>
        {
            if (o["MonitorSourceModes"] is not ManagementBaseObject[] data || o["PreferredMonitorSourceModeIndex"] is null) return;
            long index = Number(o, "PreferredMonitorSourceModeIndex");
            if (index >= 0 && index < data.Length)
                modes[Text(o, "InstanceName")] = (Number(data[index], "HorizontalActivePixels"), Number(data[index], "VerticalActivePixels"));
        }, scope);
        Query("SELECT InstanceName, MaxHorizontalImageSize, MaxVerticalImageSize FROM WmiMonitorBasicDisplayParams WHERE Active=TRUE", o =>
        {
            string id = Text(o, "InstanceName");
            if (SizeOf((int)Number(o, "MaxHorizontalImageSize"), (int)Number(o, "MaxVerticalImageSize")) is not (var w, var h)) return;
            double diagonal = Math.Sqrt((double)w * w + (double)h * h) / 2.54;
            string detail = $"{w} × {h} cm · ≈ {diagonal:F1} {T("inches")}";
            if (modes.TryGetValue(id, out var mode) && mode.Width > 0 && mode.Height > 0)
                detail += $" · ≈ {Math.Sqrt(Math.Pow(mode.Width, 2) + Math.Pow(mode.Height, 2)) / diagonal:F0} PPI ({mode.Width} × {mode.Height})";
            Add("display", names.GetValueOrDefault(id, T("panel")) + " · EDID", detail);
        }, scope);
        Query("SELECT InstanceName, VideoOutputTechnology FROM WmiMonitorConnectionParams WHERE Active=TRUE", o =>
        {
            if (o["VideoOutputTechnology"] is null) return;
            string? type = Number(o, "VideoOutputTechnology") switch
            {
                0 => "VGA", 4 => "DVI", 5 => "HDMI", 6 => "LVDS", 10 => "DisplayPort",
                11 => "eDP", 15 => "Miracast", 18 => "DisplayPort USB4", _ => null
            };
            Add("display", names.GetValueOrDefault(Text(o, "InstanceName"), T("port")), type);
        }, scope);
        ReadEdid(names, scope);
    }

    private void Network()
    {
        const string scope = @"\\.\root\StandardCimv2";
        var totals = new Dictionary<string, (long Received, long Sent)>(StringComparer.OrdinalIgnoreCase);
        Query("SELECT InterfaceDescription, ReceivedBytes, SentBytes FROM MSFT_NetAdapterStatisticsSettingData", o =>
            totals[Text(o, "InterfaceDescription")] = (Number(o, "ReceivedBytes"), Number(o, "SentBytes")), scope);
        Query("SELECT InterfaceDescription, MediaConnectState, ReceiveLinkSpeed, TransmitLinkSpeed, DriverVersionString, NdisPhysicalMedium FROM MSFT_NetAdapter WHERE HardwareInterface=TRUE", o =>
        {
            string name = Text(o, "InterfaceDescription");
            string medium = Number(o, "NdisPhysicalMedium") switch { 1 or 9 => "Wi-Fi", 14 => "Ethernet", _ => T("adapter") };
            long state = Number(o, "MediaConnectState");
            Add("network", name, $"{medium} · {T(state switch { 1 => "up", 2 => "down", _ => "unknown" })}");
            Add("network", loc["system.driver"], Text(o, "DriverVersionString"));
            long rx = Number(o, "ReceiveLinkSpeed"), tx = Number(o, "TransmitLinkSpeed");
            if (state == 1 && rx > 0 && tx > 0)
                Add("network", T("linkSpeed") + " (RX / TX)", ValueFormatter.Said($"{rx / 1e6:0.##} / {tx / 1e6:0.##} Mbit/s", loc.Culture));
            if (totals.TryGetValue(name, out var t))
                Add("network", T("received") + " / " + T("sent"), ValueFormatter.Said($"{t.Received / 1048576d:N1} / {t.Sent / 1048576d:N1} MiB", loc.Culture));
        }, scope);
    }

    internal static string? AudioFormat(byte[] data)
    {
        // MMDevices stores an 8-byte property prefix followed by WAVEFORMATEX.
        if (data.Length < 26 || BitConverter.ToUInt32(data) != 65) return null;
        int channels = BitConverter.ToUInt16(data, 10), hz = BitConverter.ToInt32(data, 12);
        int bits = BitConverter.ToUInt16(data, 22);
        if (BitConverter.ToUInt16(data, 8) == 0xFFFE && data.Length >= 48)
        {
            int validBits = BitConverter.ToUInt16(data, 26);
            if (validBits > 0 && validBits <= bits) bits = validBits;
        }
        return channels is > 0 and <= 128 && hz is > 0 and <= 1536000 && bits is > 0 and <= 64
            ? $"{hz} Hz · {bits} bit · {channels} ch" : null;
    }

    private void Audio()
    {
        foreach (string flow in new[] { "Render", "Capture" })
        {
            using var devices = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\" + flow);
            if (devices is null) continue;
            foreach (string id in devices.GetSubKeyNames())
            {
                using var device = devices.OpenSubKey(id);
                if (device?.GetValue("DeviceState") is not 1) continue;
                using var props = device.OpenSubKey("Properties");
                if (props?.GetValue("{f19f064d-082c-4e27-bc73-6882a1bb8e4c},0") is not byte[] data ||
                    AudioFormat(data) is not { } format) continue;
                var description = props.GetValue("{a45c254e-df1c-4efd-8020-67d146a850e0},2") as string;
                Add("audio", T(flow == "Render" ? "render" : "capture") + " · " + description, ValueFormatter.Said(format, loc.Culture));
            }
        }
    }

    private void Usb()
    {
        var devices = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Query("SELECT PNPDeviceID, Description FROM Win32_PnPEntity WHERE Present=TRUE AND PNPDeviceID LIKE 'USB%'", o =>
        {
            string id = Text(o, "PNPDeviceID");
            if (id.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase)) devices[id] = Text(o, "Description");
        });
        var children = devices.Keys.ToLookup(id => PciLink.ParentDeviceId(id), StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Walk(string id, string parent, string path)
        {
            if (!visited.Add(id)) return;
            string? link = UsbLink.Read(parent, id);
            Add("usb", "USB " + path, link == null ? devices[id] : $"{devices[id]} \u00b7 {link}");
            int i = 0;
            foreach (string child in children[id]) Walk(child, id, $"{path}.{++i}");
        }
        int root = 0;
        foreach (var group in children.Where(g => !devices.ContainsKey(g.Key)))
            foreach (string id in group) Walk(id, group.Key, (++root).ToString(loc.Culture));
    }

    private void Windows()
    {
        int count = 0, running = 0;
        Query("SELECT State FROM Win32_Service", o =>
        {
            count++;
            if (Text(o, "State") == "Running") running++;
        });
        if (count > 0) Add("windows", T("services"), $"{running} / {count}");
        string shared = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "shared");
        foreach (string framework in new[] { "Microsoft.NETCore.App", "Microsoft.AspNetCore.App", "Microsoft.WindowsDesktop.App" })
        {
            string folder = Path.Combine(shared, framework);
            if (!Directory.Exists(folder)) continue;
            var versions = Directory.EnumerateDirectories(folder).Select(Path.GetFileName)
                .Where(name => Version.TryParse(name, out _)).OrderBy(name => Version.Parse(name!));
            Add("windows", framework, string.Join(", ", versions));
        }
        foreach (string dll in new[] { "d3d11.dll", "d3d12.dll", "vulkan-1.dll" })
        {
            string path = Path.Combine(Environment.SystemDirectory, dll);
            if (File.Exists(path)) Add("windows", dll, System.Diagnostics.FileVersionInfo.GetVersionInfo(path).FileVersion);
        }
        Query("SELECT Name FROM Win32_OptionalFeature WHERE InstallState=1", o =>
            Add("windows", T("features"), Text(o, "Name")));
    }
}
