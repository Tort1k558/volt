using System.Reflection;
using System.Runtime.InteropServices;
using LibreHardwareMonitor.Hardware;

namespace Volt.Windows.Sources;

/// <summary>
/// The driver of AMD writes the values of a card into a block of memory that it puts into the program, and takes the block away
/// when it is restarted, for example after a game has crashed. The library (0.9.6) reads it without looking, and .NET then ends the
/// whole program; no "catch" helps (LibreHardwareMonitor #2721). So Volt looks before the library does.
/// </summary>
/// <remarks>Between the look and the reading the block can still vanish; that is less than a millisecond in every second.</remarks>
internal static class AmdLog
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly Type? Card = typeof(Computer).Assembly.GetType("LibreHardwareMonitor.Hardware.Gpu.AmdGpu");
    private static readonly FieldInfo? Started = Card?.GetField("_pmLogStarted", Any), Output = Card?.GetField("_adlPMLogStartOutput", Any);
    private static readonly FieldInfo? Address = Output?.FieldType.GetField("pLoggingAddress", Any);
    private static readonly int Size = typeof(Computer).Assembly.GetTypes().FirstOrDefault(t => t.Name == "ADLPMLogData") is { } data ? Marshal.SizeOf(data) : 0;

    /// <summary>A test tells when a new version of the library has renamed its parts.</summary>
    public static bool Possible => Started?.FieldType == typeof(bool) && Address?.FieldType == typeof(IntPtr) && Size > 0;

    /// <summary>False when the library would read memory that is gone.</summary>
    public static bool Readable(IHardware card)
    {
        if (!Possible || !Card!.IsInstanceOfType(card) || !(bool)Started!.GetValue(card)!) return true;
        return Readable((IntPtr)Address!.GetValue(Output!.GetValue(card))!, Size);
    }

    internal static bool Readable(IntPtr address, int size)
    {
        if (address == IntPtr.Zero) return false;
        for (long at = address, end = at + size; at < end;)
        {
            if (VirtualQuery((IntPtr)at, out var part, Marshal.SizeOf<Region>()) == 0) return false;
            const uint committed = 0x1000, noAccess = 0x01, guard = 0x100;
            if (part.State != committed || (part.Protect & (noAccess | guard)) != 0 || part.Protect == 0) return false;
            at = part.Base + part.Size;
        }
        return true;
    }

    /// <summary>MEMORY_BASIC_INFORMATION of 64-bit Windows.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Region { public long Base, AllocationBase; public uint AllocationProtect; public uint Partition; public long Size; public uint State, Protect, Type; private readonly uint _fill; }

    [DllImport("kernel32.dll")]
    private static extern nint VirtualQuery(IntPtr address, out Region region, nint size);
}

/// <summary>When to open a card anew whose driver has been restarted: not at once, and not again and again.</summary>
internal sealed class LostCard
{
    /// <summary>The driver needs a moment for itself.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(5), Between = TimeSpan.FromSeconds(30);
    private TimeSpan? _since, _tried;

    /// <param name="now">Any steady time.</param>
    public bool OpenAnew(bool lost, TimeSpan now)
    {
        if (!lost) { _since = null; return false; }
        _since ??= now;
        if (now - _since < Patience || now - _tried < Between) return false;
        _tried = now;
        return true;
    }
}
