using System.Diagnostics;
using Microsoft.Win32;

namespace Volt.Windows.Optimization;

public sealed class StartupItem
{
    /// <summary>Registry value or file name; also the key in StartupApproved, so it is never changed.</summary>
    public string Name { get; init; } = "";
    /// <summary>Name for people: without ".lnk".</summary>
    public string DisplayName => Name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? Name[..^4] : Name;
    public string Command { get; init; } = "";
    /// <summary>HKCU Run, HKLM Run, HKLM Run32, Startup (user), Startup (all users).</summary>
    public string Location { get; init; } = "";
    public bool Enabled { get; set; }
    public string Publisher { get; init; } = "";
    public bool MachineWide { get; init; }
    internal RegistryHive ApprovedHive { get; init; }
    internal string ApprovedKey { get; init; } = "";
}

/// <summary>
/// Programs that start with Windows, enabled or disabled the same way Task Manager does (the StartupApproved
/// registry keys), so the change is visible and reversible in Task Manager too. Entries are never deleted.
/// </summary>
public static class StartupManager
{
    private const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved";

    public static List<StartupItem> Read()
    {
        var list = new List<StartupItem>();
        void FromRun(RegistryHive hive, string path, string location, string approvedSub)
        {
            try
            {
                using var key = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64).OpenSubKey(path);
                if (key is null) return;
                foreach (string name in key.GetValueNames())
                {
                    if (name.Length == 0) continue;
                    string command = key.GetValue(name)?.ToString() ?? "";
                    list.Add(new StartupItem
                    {
                        Name = name, Command = command, Location = location, MachineWide = hive == RegistryHive.LocalMachine,
                        ApprovedHive = hive, ApprovedKey = $@"{Approved}\{approvedSub}",
                        Enabled = IsEnabled(hive, $@"{Approved}\{approvedSub}", name), Publisher = PublisherOf(command),
                    });
                }
            }
            catch (Exception) { /* unreadable key */ }
        }
        FromRun(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", "HKCU Run", "Run");
        FromRun(RegistryHive.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Run", "HKLM Run", "Run");
        FromRun(RegistryHive.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", "HKLM Run (32-bit)", "Run32");

        void FromFolder(Environment.SpecialFolder folder, RegistryHive hive, string location)
        {
            try
            {
                string dir = Environment.GetFolderPath(folder);
                if (!Directory.Exists(dir)) return;
                foreach (string file in Directory.GetFiles(dir))
                {
                    string name = Path.GetFileName(file);
                    if (name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                    list.Add(new StartupItem
                    {
                        Name = name, Command = file, Location = location, MachineWide = hive == RegistryHive.LocalMachine,
                        ApprovedHive = hive, ApprovedKey = $@"{Approved}\StartupFolder",
                        Enabled = IsEnabled(hive, $@"{Approved}\StartupFolder", name),
                        Publisher = PublisherOf(file.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? ShortcutTarget(file) : file),
                    });
                }
            }
            catch (Exception) { }
        }
        FromFolder(Environment.SpecialFolder.Startup, RegistryHive.CurrentUser, "Startup");
        FromFolder(Environment.SpecialFolder.CommonStartup, RegistryHive.LocalMachine, "Startup (all users)");
        return list.OrderBy(i => !i.Enabled).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Task Manager's format: 12 bytes, the first one even (02/06) = enabled, odd (03/07) = disabled; absent = enabled.</summary>
    internal static bool IsEnabled(RegistryHive hive, string approvedKey, string name)
    {
        using var key = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64).OpenSubKey(approvedKey);
        return key?.GetValue(name) is not byte[] data || data.Length == 0 || (data[0] & 1) == 0;
    }

    internal static byte[] Encode(bool enabled, DateTime utcNow)
    {
        var data = new byte[12];
        data[0] = enabled ? (byte)2 : (byte)3;
        if (!enabled) BitConverter.GetBytes(utcNow.ToFileTimeUtc()).CopyTo(data, 4);
        return data;
    }

    public static void SetEnabled(StartupItem item, bool enabled)
    {
        using var key = RegistryKey.OpenBaseKey(item.ApprovedHive, RegistryView.Registry64).CreateSubKey(item.ApprovedKey, writable: true);
        key.SetValue(item.Name, Encode(enabled, DateTime.UtcNow), RegistryValueKind.Binary);
        item.Enabled = enabled;
    }

    /// <summary>Company name from the executable's version information, if the command points to a file.</summary>
    public static string PublisherOf(string command)
    {
        try
        {
            string path = ExecutablePath(command);
            if (path.Length == 0 || !File.Exists(path)) return "";
            return FileVersionInfo.GetVersionInfo(path).CompanyName?.Trim() ?? "";
        }
        catch (Exception) { return ""; }
    }

    /// <summary>The file a shortcut points to (through the Windows Script Host), or "" if it cannot be read.</summary>
    public static string ShortcutTarget(string lnk)
    {
        object? shell = null, shortcut = null;
        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type is null) return "";
            shell = Activator.CreateInstance(type);
            shortcut = type.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, [lnk]);
            string target = shortcut?.GetType().InvokeMember("TargetPath", System.Reflection.BindingFlags.GetProperty, null, shortcut, null) as string ?? "";
            return target.Length > 0 ? "\"" + target + "\"" : "";
        }
        catch (Exception) { return ""; }
        finally
        {
            if (shortcut is not null && System.Runtime.InteropServices.Marshal.IsComObject(shortcut)) System.Runtime.InteropServices.Marshal.ReleaseComObject(shortcut);
            if (shell is not null && System.Runtime.InteropServices.Marshal.IsComObject(shell)) System.Runtime.InteropServices.Marshal.ReleaseComObject(shell);
        }
    }

    public static string ExecutablePath(string command)
    {
        command = Environment.ExpandEnvironmentVariables(command.Trim());
        if (command.StartsWith('"'))
        {
            int end = command.IndexOf('"', 1);
            return end > 1 ? command[1..end] : "";
        }
        int exe = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return exe > 0 ? command[..(exe + 4)] : command;
    }
}
