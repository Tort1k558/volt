using System.Management;

namespace Volt.Windows.Inventory;

/// <summary>
/// Asks Windows (WMI). Soon after a start it may need longer than four seconds for its first answers. Taking that for "nothing
/// there" left two thirds of a page out on a server that had just been started, so whoever stays silent is asked once more, with patience.
/// </summary>
internal static class PatientQuery
{
    public static void Run(string scope, string query, Action<ManagementBaseObject> visit) => Ask(patience =>
    {
        bool any = false;
        try
        {
            using var search = new ManagementObjectSearcher(scope, query, new System.Management.EnumerationOptions { Timeout = patience, Rewindable = false });
            using var items = search.Get();
            foreach (ManagementBaseObject item in items)
            {
                any = true;
                using (item) visit(item);
            }
            return true;
        }
        catch (ManagementException e) when (e.ErrorCode == ManagementStatus.Timedout && !any) { return false; } // what has begun is not told twice
    });

    /// <param name="ask">Returns false when there was no answer in time.</param>
    internal static void Ask(Func<TimeSpan, bool> ask) { if (!ask(TimeSpan.FromSeconds(4))) ask(TimeSpan.FromSeconds(25)); }
}
