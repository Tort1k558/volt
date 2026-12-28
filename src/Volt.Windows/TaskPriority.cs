using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Volt.Windows;

/// <summary>
/// The Task Scheduler gives a program of its usual priority 7 less of everything: processor, drive and memory. Started together with
/// Windows in this way, Volt measured a quarter of the true speed of a drive with many requests at a time, because Windows holds them
/// back. Tasks of earlier versions still say 7, so the program itself puts it right.
/// </summary>
public static class TaskPriority
{
    private const int IoPriority = 33, NormalIo = 2, NormalMemory = 5;

    /// <summary>The priority for the drive: 0 very low, 1 low, 2 normal; -1 when Windows does not tell.</summary>
    public static int Drive()
    {
        using var me = Process.GetCurrentProcess();
        return NtQueryInformationProcess(me.Handle, IoPriority, out int value, sizeof(int), IntPtr.Zero) == 0 ? value : -1;
    }

    /// <summary>Undoes what the Task Scheduler has done. Whoever lowered only the processor priority meant it; that stays.</summary>
    /// <returns>Whether there was something to undo.</returns>
    public static bool Restore()
    {
        try
        {
            using var me = Process.GetCurrentProcess();
            if (me.PriorityClass != ProcessPriorityClass.BelowNormal || Drive() is not 1) return false;
            me.PriorityClass = ProcessPriorityClass.Normal;
            int io = NormalIo, memory = NormalMemory;
            _ = NtSetInformationProcess(me.Handle, IoPriority, ref io, sizeof(int));
            _ = SetProcessInformation(me.Handle, 0, ref memory, sizeof(int));
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { return false; }
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(IntPtr process, int kind, out int value, int size, IntPtr returned);
    [DllImport("ntdll.dll")]
    internal static extern int NtSetInformationProcess(IntPtr process, int kind, ref int value, int size);
    [DllImport("kernel32.dll")]
    private static extern bool SetProcessInformation(IntPtr process, int kind, ref int value, int size);
}
