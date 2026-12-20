using System.Globalization;
using Microsoft.Win32;

namespace Volt.Windows.Drivers;

/// <summary>A driver Windows Update offers for a device of this PC.</summary>
public sealed record DriverOffer(string UpdateId, string Title, string Manufacturer, string DriverClass, DateTime? Date, string Model, long SizeBytes);

public sealed record DriverInstallResult(string UpdateId, string Title, bool Succeeded, string Code);

/// <summary>
/// Drivers from the Microsoft driver catalog through the Windows Update Agent (the same source Windows uses; every
/// driver is signed by Microsoft). If Windows Update is blocked by policy (for example a placeholder WSUS server),
/// the block can be lifted only for the duration of the search or the installation and is put back afterwards.
/// Automatic updates stay off. Searching works without rights; lifting the block and installing need administrator.
/// </summary>
public static class DriverUpdater
{
    private const string Policy = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";

    /// <summary>Windows Update cannot reach Microsoft: a WSUS server is forced or internet locations are disabled.</summary>
    public static bool BlockedByPolicy()
    {
        using var wu = Registry.LocalMachine.OpenSubKey(Policy);
        using var au = Registry.LocalMachine.OpenSubKey(Policy + @"\AU");
        return au?.GetValue("UseWUServer") is 1 || wu?.GetValue("DoNotConnectToWindowsUpdateInternetLocations") is 1;
    }

    public static List<DriverOffer> Search(bool liftBlock, CancellationToken cancellation = default) =>
        WithAccess(liftBlock, () => ToOffers(Find(cancellation)));

    public static (List<DriverInstallResult> Results, bool RebootRequired) Install(IReadOnlyCollection<string> updateIds, bool liftBlock, IProgress<string>? progress = null, CancellationToken cancellation = default) =>
        WithAccess(liftBlock, () =>
        {
            dynamic found = Find(cancellation);
            dynamic session = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.Session")!)!;
            dynamic selection = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.UpdateColl")!)!;
            var titles = new Dictionary<string, string>();
            for (int i = 0; i < found.Count; i++)
            {
                dynamic u = found.Item(i);
                string id = u.Identity.UpdateID;
                if (!updateIds.Contains(id)) continue;
                if (!(bool)u.EulaAccepted) u.AcceptEula();
                selection.Add(u);
                titles[id] = u.Title;
            }
            var results = new List<DriverInstallResult>();
            if (selection.Count == 0) return (results, false);
            cancellation.ThrowIfCancellationRequested();
            progress?.Report("download");
            dynamic downloader = session.CreateUpdateDownloader();
            downloader.Updates = selection;
            downloader.Download();
            cancellation.ThrowIfCancellationRequested();
            progress?.Report("install");
            dynamic installer = session.CreateUpdateInstaller();
            installer.Updates = selection;
            dynamic result = installer.Install();
            for (int i = 0; i < selection.Count; i++)
            {
                dynamic u = selection.Item(i);
                dynamic r = result.GetUpdateResult(i);
                int code = (int)r.ResultCode; // 2 = succeeded, 3 = succeeded with errors, 4 = failed, 5 = aborted
                string id = u.Identity.UpdateID;
                results.Add(new DriverInstallResult(id, titles.GetValueOrDefault(id, id), code is 2 or 3, ((int)r.HResult).ToString("X8", CultureInfo.InvariantCulture)));
            }
            return (results, (bool)result.RebootRequired);
        });

    private static dynamic Find(CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        dynamic session = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.Session")!)!;
        dynamic searcher = session.CreateUpdateSearcher();
        searcher.ServerSelection = 2; // Windows Update
        return searcher.Search("IsInstalled=0 and Type='Driver'").Updates;
    }

    private static List<DriverOffer> ToOffers(dynamic updates)
    {
        var list = new List<DriverOffer>();
        for (int i = 0; i < updates.Count; i++)
        {
            dynamic u = updates.Item(i);
            DateTime? date = null;
            try { date = (DateTime)u.DriverVerDate; } catch (Exception) { }
            list.Add(new DriverOffer((string)u.Identity.UpdateID, (string)u.Title, (string)(u.DriverManufacturer ?? ""), (string)(u.DriverClass ?? ""), date,
                (string)(u.DriverModel ?? ""), Convert.ToInt64(u.MaxDownloadSize, CultureInfo.InvariantCulture)));
        }
        return list;
    }

    /// <summary>Runs <paramref name="work"/> with the Windows Update block lifted (if asked) and always restores it.</summary>
    private static T WithAccess<T>(bool liftBlock, Func<T> work)
    {
        if (!liftBlock || !BlockedByPolicy()) return work();
        var saved = Capture();
        try
        {
            using (var au = Registry.LocalMachine.CreateSubKey(Policy + @"\AU", writable: true)) au.SetValue("UseWUServer", 0, RegistryValueKind.DWord);
            using (var wu = Registry.LocalMachine.CreateSubKey(Policy, writable: true)) wu.SetValue("DoNotConnectToWindowsUpdateInternetLocations", 0, RegistryValueKind.DWord);
            RestartService();
            return work();
        }
        finally
        {
            Restore(saved);
            RestartService();
        }
    }

    private sealed record Saved(object? UseWuServer, object? DoNotConnect);

    private static Saved Capture()
    {
        using var wu = Registry.LocalMachine.OpenSubKey(Policy);
        using var au = Registry.LocalMachine.OpenSubKey(Policy + @"\AU");
        return new Saved(au?.GetValue("UseWUServer"), wu?.GetValue("DoNotConnectToWindowsUpdateInternetLocations"));
    }

    private static void Restore(Saved s)
    {
        using (var au = Registry.LocalMachine.CreateSubKey(Policy + @"\AU", writable: true))
        {
            if (s.UseWuServer is null) au.DeleteValue("UseWUServer", throwOnMissingValue: false);
            else au.SetValue("UseWUServer", s.UseWuServer, RegistryValueKind.DWord);
        }
        using var wu = Registry.LocalMachine.CreateSubKey(Policy, writable: true);
        if (s.DoNotConnect is null) wu.DeleteValue("DoNotConnectToWindowsUpdateInternetLocations", throwOnMissingValue: false);
        else wu.SetValue("DoNotConnectToWindowsUpdateInternetLocations", s.DoNotConnect, RegistryValueKind.DWord);
    }

    /// <summary>The service reads the policy at start; restarting it makes the change effective at once.</summary>
    private static void RestartService()
    {
        Optimization.Shell.Run("net.exe", "stop wuauserv", throwOnError: false, timeoutMs: 60_000);
        Optimization.Shell.Run("net.exe", "start wuauserv", throwOnError: false, timeoutMs: 60_000);
    }
}
