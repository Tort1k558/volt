using System.Diagnostics;
using System.Management;
using Microsoft.Win32;
using Volt.Core.Localization;

namespace Volt.Windows.Inventory;

/// <summary>Local UI only. Never read command lines, environment blocks, user profiles or task actions.</summary>
public static class SoftwareInventory
{
    public static List<HardwareFact> Read(Localizer loc)
    {
        var items = new HashSet<HardwareFact>();
        void Add(string group, string? name, string? detail)
        {
            if (!string.IsNullOrWhiteSpace(name))
                items.Add(new(group, name.Trim(), string.IsNullOrWhiteSpace(detail) ? ValueFormatter.Missing : detail.Trim()));
        }

        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var apps = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                if (apps == null) continue;
                foreach (string sub in apps.GetSubKeyNames())
                {
                    using var app = apps.OpenSubKey(sub);
                    if (app == null || app.GetValue("SystemComponent") is 1) continue;
                    Add("programs", app.GetValue("DisplayName") as string, app.GetValue("DisplayVersion") as string);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }

        var processes = new Dictionary<string, (int Count, long Memory)>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    string name = p.ProcessName;
                    var current = processes.GetValueOrDefault(name);
                    processes[name] = (current.Count + 1, current.Memory + p.WorkingSet64);
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException) { }
            }
        }
        foreach (var (name, stats) in processes)
            Add("processes", name, $"×{stats.Count} · {loc["hw.processMemory"]}: {ValueFormatter.Bytes(stats.Memory, loc.Culture)}");

        void Query(string scope, string sql, Action<ManagementBaseObject> visit)
        {
            try
            {
                using var search = new ManagementObjectSearcher(scope, sql,
                    new System.Management.EnumerationOptions { Timeout = TimeSpan.FromSeconds(5), Rewindable = false });
                using var result = search.Get();
                foreach (ManagementBaseObject o in result)
                    using (o) visit(o);
            }
            catch (Exception e) when (e is ManagementException or UnauthorizedAccessException or TimeoutException or System.Runtime.InteropServices.COMException) { }
        }
        Query(@"\\.\root\cimv2", "SELECT DisplayName, StartMode, State FROM Win32_Service", o =>
            Add("serviceList", o["DisplayName"] as string, $"{o["State"]} · {o["StartMode"]}"));
        Query(@"\\.\root\Microsoft\Windows\TaskScheduler", "SELECT TaskName, State FROM MSFT_ScheduledTask", o =>
        {
            string? name = o["TaskName"] as string;
            int sid = name?.IndexOf("S-1-5-", StringComparison.OrdinalIgnoreCase) ?? -1;
            if (sid >= 0) name = name![..sid].TrimEnd('-', ' ');
            Add("tasks", name, loc[Convert.ToInt32(o["State"]) switch
            {
                1 => "hw.inactive", 2 or 3 => "hw.active", 4 => "hw.running", _ => "hw.unknown"
            }]);
        });
        foreach (string file in new[] { "ucrtbase", "msvcp140", "vcruntime140", "vcruntime140_1", "msvcp120", "msvcr120",
                     "d3dcompiler_47", "opengl32", "OpenCL", "dxgi", "winmm", "xinput1_4", "XAudio2_9", "mfplat", "webservices" })
        {
            string path = Path.Combine(Environment.SystemDirectory, file + ".dll");
            if (File.Exists(path)) Add("libraries", file + ".dll", FileVersionInfo.GetVersionInfo(path).FileVersion);
        }
        return items.OrderBy(i => i.Label, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}
