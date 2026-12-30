using System.IO;
using System.Diagnostics;
using Microsoft.Win32;
using Volt.Windows.Optimization;

namespace Volt.Desktop.Services;

public enum AutostartMode { Off = 0, User = 1, Elevated = 2 }

/// <summary>
/// Starting Volt with Windows, minimised to the notification area. "User" uses the per-user Run key (no rights
/// needed); "Elevated" uses a Task Scheduler logon task with highest privileges, so all sensors work without a UAC
/// prompt (creating or removing the task needs administrator rights once).
/// </summary>
public static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Volt";
    public const string TaskName = "Volt (start at logon)";
    public const string MinimizedArgument = "--minimized";

    private static string Exe => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "Volt.exe");

    public static AutostartMode Current()
    {
        if (TaskExists()) return AutostartMode.Elevated;
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(ValueName) is string ? AutostartMode.User : AutostartMode.Off;
    }

    /// <summary>True when the registered command points to a different Volt.exe (the app was moved or updated elsewhere).</summary>
    public static bool PointsElsewhere()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(ValueName) is string cmd && !cmd.Contains(Exe, StringComparison.OrdinalIgnoreCase);
    }

    public static void Set(AutostartMode mode, bool elevated)
    {
        if (mode == AutostartMode.Elevated && !elevated) throw new UnauthorizedAccessException("admin");
        // It would start when the owner of the password signs in, not whoever has asked for it.
        if (mode != AutostartMode.Off && Volt.Windows.SessionAccount.Stranger() is not null) throw new UnauthorizedAccessException("account");
        if (TaskExists() && mode != AutostartMode.Elevated)
        {
            if (!elevated) throw new UnauthorizedAccessException("admin");
            Shell.Run("schtasks.exe", $"/Delete /TN \"{TaskName}\" /F", throwOnError: false);
        }
        using (var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true))
        {
            if (mode == AutostartMode.User) key.SetValue(ValueName, $"\"{Exe}\" {MinimizedArgument}");
            else key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        if (mode == AutostartMode.Elevated)
        {
            string xml = Path.Combine(Path.GetTempPath(), $"volt-task-{Guid.NewGuid():N}.xml");
            try
            {
                File.WriteAllText(xml, TaskXml(Exe, Environment.UserDomainName + "\\" + Environment.UserName), System.Text.Encoding.Unicode);
                Shell.Run("schtasks.exe", $"/Create /TN \"{TaskName}\" /XML \"{xml}\" /F");
            }
            finally
            {
                File.Delete(xml);
            }
        }
    }

    /// <summary>
    /// Logon task for one user, highest privileges, 20 s delay so the desktop and drivers settle; runs on battery and
    /// has no time limit (Volt is a long-running monitor).
    /// </summary>
    public static string TaskXml(string exe, string user)
    {
        static string E(string s) => System.Security.SecurityElement.Escape(s);
        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo><Description>Starts Volt minimised to the notification area at logon.</Description></RegistrationInfo>
              <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{E(user)}</UserId><Delay>PT20S</Delay></LogonTrigger></Triggers>
              <Principals><Principal id="Author"><UserId>{E(user)}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>5</Priority>
                <Enabled>true</Enabled>
              </Settings>
              <Actions Context="Author"><Exec><Command>{E(exe)}</Command><Arguments>{MinimizedArgument}</Arguments></Exec></Actions>
            </Task>
            """;
    }

    /// <summary>"--autostart=off|user|elevated": applied by an elevated copy of Volt started from Settings.</summary>
    public const string HelperArgument = "--autostart=";

    /// <summary>Runs this executable elevated just to change the mode; returns false if the UAC prompt was declined.</summary>
    public static bool SetViaElevatedHelper(AutostartMode mode)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(Exe, HelperArgument + mode.ToString().ToLowerInvariant()) { UseShellExecute = true, Verb = "runas" });
            p?.WaitForExit(60_000);
            return p?.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    private static bool TaskExists()
    {
        try
        {
            var info = new ProcessStartInfo("schtasks.exe", $"/Query /TN \"{TaskName}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using var p = Process.Start(info)!;
            p.StandardOutput.ReadToEnd();
            p.WaitForExit(10_000);
            return p.ExitCode == 0;
        }
        catch (Exception) { return false; }
    }
}

/// <summary>
/// "Always run as administrator" without a UAC prompt every time: an on-demand Task Scheduler task with highest
/// privileges is created once (one UAC prompt); later starts without rights just run that task and exit.
/// </summary>
public static class ElevatedLauncher
{
    public const string TaskName = "Volt (administrator)";
    public const string CreateArgument = "--create-elevated-launcher";
    public const string NoElevateArgument = "--no-elevate";
    /// <summary>Followed by the number of the process that has to end first.</summary>
    public const string AfterArgument = "--after=";

    private static string Exe => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "Volt.exe");

    public static bool IsElevated()
    {
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        return new System.Security.Principal.WindowsPrincipal(identity).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
    }

    /// <summary>The task exists and starts this very Volt.exe (a moved or updated copy needs a new task).</summary>
    public static bool TaskMatches()
    {
        try
        {
            var info = new ProcessStartInfo("schtasks.exe", $"/Query /TN \"{TaskName}\" /XML") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using var p = Process.Start(info)!;
            string xml = p.StandardOutput.ReadToEnd();
            p.WaitForExit(10_000);
            return p.ExitCode == 0 && xml.Contains(System.Security.SecurityElement.Escape(Exe), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception) { return false; }
    }

    public static string TaskXml(string exe, string user)
    {
        static string E(string s) => System.Security.SecurityElement.Escape(s);
        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo><Description>Starts Volt with administrator rights on request, without a UAC prompt.</Description></RegistrationInfo>
              <Triggers />
              <Principals><Principal id="Author"><UserId>{E(user)}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>5</Priority>
                <Enabled>true</Enabled>
              </Settings>
              <Actions Context="Author"><Exec><Command>{E(exe)}</Command></Exec></Actions>
            </Task>
            """;
    }

    /// <summary>Creates or replaces the task (needs administrator rights).</summary>
    public static void CreateTask()
    {
        string xml = Path.Combine(Path.GetTempPath(), $"volt-launcher-{Guid.NewGuid():N}.xml");
        try
        {
            File.WriteAllText(xml, TaskXml(Exe, Environment.UserDomainName + "\\" + Environment.UserName), System.Text.Encoding.Unicode);
            Volt.Windows.Optimization.Shell.Run("schtasks.exe", $"/Create /TN \"{TaskName}\" /XML \"{xml}\" /F");
        }
        finally { File.Delete(xml); }
    }

    public static void DeleteTask() =>
        Volt.Windows.Optimization.Shell.Run("schtasks.exe", $"/Delete /TN \"{TaskName}\" /F", throwOnError: false);

    /// <summary>
    /// Called at start without rights. Returns true when an elevated Volt was started (this process should exit);
    /// false when the user declined the UAC prompt or something failed (continue without rights).
    /// </summary>
    public static bool Relaunch()
    {
        try
        {
            if (TaskMatches())
            {
                Volt.Windows.Optimization.Shell.Run("schtasks.exe", $"/Run /TN \"{TaskName}\"");
                return true;
            }
            // One UAC prompt: the elevated copy creates the task and continues as the app.
            using var p = Process.Start(new ProcessStartInfo(Exe, CreateArgument) { UseShellExecute = true, Verb = "runas" });
            return p is not null;
        }
        catch (System.ComponentModel.Win32Exception) { return false; } // UAC prompt declined
        catch (Exception) { return false; }
    }
}
