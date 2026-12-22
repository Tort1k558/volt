using System.Runtime.InteropServices;

namespace Volt.Windows.Inventory;

public sealed record ScheduledJob(string Name, string Path, int State, DateTime? LastRun, DateTime? NextRun, int? Result);
public sealed record JobReport(IReadOnlyList<ScheduledJob> Jobs, int Skipped);

/// <summary>Local scheduler metadata. No task definitions, arguments or credentials.</summary>
public static class ScheduledJobs
{
    public static JobReport Read()
    {
        var jobs = new List<ScheduledJob>();
        int skipped = 0;
        using var service = new ComHandle(Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true)!)!);
        service.Value.Connect();
        using var root = new ComHandle(service.Value.GetFolder(@"\"));
        Visit(root, 0);
        return new(jobs.OrderBy(j => j.Name, StringComparer.CurrentCultureIgnoreCase).ToList(), skipped);

        void Visit(ComHandle folder, int depth)
        {
            if (depth > 64) { skipped++; return; }
            try
            {
                using var tasks = new ComHandle(folder.Value.GetTasks(1));
                int count = tasks.Value.Count;
                for (int i = 1; i <= count; i++)
                {
                    try
                    {
                        using var task = new ComHandle(tasks.Value[i]);
                        const int hasNotRun = 0x41303;
                        int result = task.Value.LastTaskResult;
                        DateTime? last = result == hasNotRun ? null : Valid((DateTime)task.Value.LastRunTime);
                        DateTime? next = Valid((DateTime)task.Value.NextRunTime);
                        int state = task.Value.State;
                        jobs.Add(new((string)task.Value.Name, (string)task.Value.Path, state, last,
                            state == 1 ? null : next, last.HasValue && state != 4 ? result : null));
                    }
                    catch (Exception ex) when (ex is COMException or UnauthorizedAccessException) { skipped++; }
                }
            }
            catch (Exception ex) when (ex is COMException or UnauthorizedAccessException) { skipped++; }
            try
            {
                using var folders = new ComHandle(folder.Value.GetFolders(0));
                int count = folders.Value.Count;
                for (int i = 1; i <= count; i++)
                {
                    try
                    {
                        using var child = new ComHandle(folders.Value[i]);
                        Visit(child, depth + 1);
                    }
                    catch (Exception ex) when (ex is COMException or UnauthorizedAccessException) { skipped++; }
                }
            }
            catch (Exception ex) when (ex is COMException or UnauthorizedAccessException) { skipped++; }
        }
    }

    private static DateTime? Valid(DateTime time) => time.Year >= 1901 ? time : null;

    private sealed class ComHandle(object instance) : IDisposable
    {
        public dynamic Value => instance;
        public void Dispose() => Marshal.ReleaseComObject(instance);
    }
}
