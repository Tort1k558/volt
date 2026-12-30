using System.Diagnostics;
using Microsoft.Win32;

namespace Volt.Windows.Optimization;

public sealed class StartupItem
{
    /// <summary>Registry value or file name; also the key in StartupApproved, so it is never changed.</summary>
    public string Name { get; init; } = "";
    /// <summary>Name for people: without ".lnk".</summary>
    public string DisplayName => Title.Length > 0 ? Title : Name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? Name[..^4] : Name;
    /// <summary>Name of an app from the Microsoft Store; the other fields then hold its internal names.</summary>
    internal string Title { get; init; } = "";
    /// <summary>Its startup is kept in a key of its own instead of StartupApproved.</summary>
    internal bool Packaged { get; init; }
    public string Command { get; init; } = "";
    /// <summary>What a shortcut leads to; "" for all others.</summary>
    internal string Target { get; init; } = "";
    /// <summary>What is really started.</summary>
    public string Launch => Target.Length > 0 ? Target : Command;
    /// <summary>Whether a process with this file belongs to this entry.</summary>
    public bool Starts(string path)
    {
        if (!Packaged) return new Inventory.BootDegrader("", 0, 0, 0, path).BelongsTo(DisplayName, Launch);
        // "Name_PublisherId" lies in "Name_Version_Architecture_Resource_PublisherId".
        int at = Command.LastIndexOf('_');
        return at > 0 && path.Contains(@"\WindowsApps\" + Command[..at] + "_", StringComparison.OrdinalIgnoreCase) && path.Contains(Command[at..] + @"\", StringComparison.OrdinalIgnoreCase);
    }
    /// <summary>HKCU Run, HKLM Run, HKLM Run32, Startup (user), Startup (all users).</summary>
    public string Location { get; init; } = "";
    public bool Enabled { get; set; }
    public string Publisher { get; init; } = "";
    /// <summary>"powershell", when that runs the real program: then the publisher of what is started is not known.</summary>
    public string Through { get; init; } = "";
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
                        Enabled = IsEnabled(hive, $@"{Approved}\{approvedSub}", name), Publisher = PublisherOf(command), Through = ThroughOf(command),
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
                    string target = file.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? ShortcutTarget(file) : file;
                    list.Add(new StartupItem
                    {
                        Name = name, Command = file, Target = target == file ? "" : target, Location = location, MachineWide = hive == RegistryHive.LocalMachine,
                        ApprovedHive = hive, ApprovedKey = $@"{Approved}\StartupFolder",
                        Enabled = IsEnabled(hive, $@"{Approved}\StartupFolder", name),
                        Publisher = PublisherOf(target), Through = ThroughOf(target),
                    });
                }
            }
            catch (Exception) { }
        }
        FromFolder(Environment.SpecialFolder.Startup, RegistryHive.CurrentUser, "Startup");
        FromFolder(Environment.SpecialFolder.CommonStartup, RegistryHive.LocalMachine, "Startup (all users)");
        try { list.AddRange(ReadPackaged(SystemAppData, PackageNames())); } catch (Exception) { /* unreadable key */ }
        return list.OrderBy(i => !i.Enabled).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    // ---- apps from the Microsoft Store ----
    private const string AppModel = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel", SystemAppData = AppModel + @"\SystemAppData";

    /// <summary>
    /// They ask Windows to be started and do not stand in the Run keys. State: 1 = turned off by the user, 2 = on. 0 = the app has
    /// never asked, 3 and 4 = decided by a policy; those are left out.
    /// </summary>
    internal static List<StartupItem> ReadPackaged(string root, IReadOnlyDictionary<string, string> names)
    {
        var list = new List<StartupItem>();
        using var all = Registry.CurrentUser.OpenSubKey(root);
        foreach (string family in all?.GetSubKeyNames() ?? [])
        {
            using var package = all!.OpenSubKey(family);
            foreach (string task in package?.GetSubKeyNames() ?? [])
            {
                using var key = package!.OpenSubKey(task);
                if (key?.GetValue("State") is not int state || state is not (1 or 2) || !names.TryGetValue(family, out string? title)) continue; // without a name it has been removed
                list.Add(new StartupItem { Name = task, Title = title, Command = family, Location = "Microsoft Store", Packaged = true, ApprovedHive = RegistryHive.CurrentUser, ApprovedKey = $@"{root}\{family}\{task}", Enabled = state == 2 });
            }
        }
        return list;
    }

    /// <summary>Installed packages: "Name_PublisherId" and the name for people.</summary>
    private static Dictionary<string, string> PackageNames()
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var all = Registry.CurrentUser.OpenSubKey(AppModel + @"\Repository\Packages");
        foreach (string full in all?.GetSubKeyNames() ?? [])
        {
            // Name_Version_Architecture_Resource_PublisherId
            var p = full.Split('_');
            if (p.Length != 5) continue;
            using var key = all!.OpenSubKey(full);
            string name = key?.GetValue("DisplayName") as string ?? "";
            if (Resource(full, name) is { } source)
            {
                var text = new char[512];
                name = SHLoadIndirectString(source, text, text.Length, IntPtr.Zero) == 0 ? new string(text, 0, Math.Max(0, Array.IndexOf(text, '\0'))) : "";
            }
            names[$"{p[0]}_{p[4]}"] = name.Length > 0 && !name.StartsWith("ms-resource", StringComparison.OrdinalIgnoreCase) ? name : p[0];
        }
        return names;
    }

    /// <summary>
    /// Most packages give a reference instead of a name: "ms-resource:AppName". Windows only follows it with the full name of the
    /// package and the whole path; otherwise it returns the reference itself and calls that a success.
    /// </summary>
    /// <returns>What to ask for; null when the text is the name already.</returns>
    internal static string? Resource(string package, string name)
    {
        const string prefix = "ms-resource:";
        if (name.StartsWith('@')) return name;
        if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        string key = name[prefix.Length..], id = package.Split('_')[0];
        string path = key.StartsWith("///", StringComparison.Ordinal) ? $"//{id}/{key[3..]}" : key.StartsWith("//", StringComparison.Ordinal) ? key
            : key.StartsWith('/') ? $"//{id}{key}" : key.Contains('/') ? $"//{id}/{key}" : $"//{id}/Resources/{key}";
        return $"@{{{package}?{prefix}{path}}}";
    }

    [System.Runtime.InteropServices.DllImport("shlwapi.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SHLoadIndirectString(string source, [System.Runtime.InteropServices.Out] char[] text, int length, IntPtr reserved);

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
        if (item.Packaged)
        {
            // What Task Manager writes. A key that has gone belonged to an app that has been removed.
            using var app = Registry.CurrentUser.OpenSubKey(item.ApprovedKey, writable: true) ?? throw new IOException(item.DisplayName);
            app.SetValue("State", enabled ? 2 : 1, RegistryValueKind.DWord);
            if (enabled) app.SetValue("UserEnabledStartupOnce", 1, RegistryValueKind.DWord);
            else app.SetValue("LastDisabledTime", DateTimeOffset.UtcNow.ToUnixTimeSeconds(), RegistryValueKind.QWord);
            item.Enabled = enabled;
            return;
        }
        using var key = RegistryKey.OpenBaseKey(item.ApprovedHive, RegistryView.Registry64).CreateSubKey(item.ApprovedKey, writable: true);
        key.SetValue(item.Name, Encode(enabled, DateTime.UtcNow), RegistryValueKind.Binary);
        item.Enabled = enabled;
    }

    private static readonly HashSet<string> Runners = new(["powershell", "pwsh", "cmd", "wscript", "cscript", "mshta", "rundll32", "regsvr32", "python", "pythonw", "node", "java", "javaw", "conhost", "wt"], StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string> ScriptRunners = new(StringComparer.OrdinalIgnoreCase) { [".vbs"] = "wscript", [".js"] = "wscript", [".wsf"] = "wscript", [".bat"] = "cmd", [".cmd"] = "cmd", [".ps1"] = "powershell" };

    /// <summary>
    /// The program of Windows, or the like, that only runs a script or a library, or "". Its publisher says nothing about what is
    /// started: a harmful script would be listed as a program of Microsoft.
    /// </summary>
    internal static string ThroughOf(string command)
    {
        string path = ExecutablePath(command), name = Path.GetFileNameWithoutExtension(path);
        return ScriptRunners.TryGetValue(Path.GetExtension(path), out string? runner) ? runner : Runners.Contains(name) ? name.ToLowerInvariant() : "";
    }

    /// <summary>Company name from the executable's version information, if the command points to a file.</summary>
    public static string PublisherOf(string command)
    {
        try
        {
            string path = ExecutablePath(command);
            if (path.Length == 0 || !File.Exists(path) || ThroughOf(command).Length > 0) return "";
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
