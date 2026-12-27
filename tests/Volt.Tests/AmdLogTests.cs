using System.Runtime.InteropServices;
using Volt.Windows.Sources;

namespace Volt.Tests;

public class AmdLogTests
{
    [DllImport("kernel32.dll")] private static extern IntPtr VirtualAlloc(IntPtr address, nint size, uint type, uint protect);
    [DllImport("kernel32.dll")] private static extern bool VirtualFree(IntPtr address, nint size, uint type);

    /// <summary>The library offers no way to ask, so its own fields are read. A new version may rename them.</summary>
    [Fact]
    public void The_library_still_keeps_the_address_where_volt_looks() => Assert.True(AmdLog.Possible);

    /// <summary>The way it was reported: the block is there, then the driver takes it away.</summary>
    [Fact]
    public void Memory_that_was_taken_away_is_noticed()
    {
        IntPtr block = VirtualAlloc(IntPtr.Zero, 65536, 0x3000, 4);
        Assert.True(AmdLog.Readable(block, 4096));
        Assert.True(AmdLog.Readable(block + 100, 65536 - 100));
        Assert.True(VirtualFree(block + 4096, 4096, 0x4000)); // only a part of it
        Assert.True(AmdLog.Readable(block, 4096));
        Assert.False(AmdLog.Readable(block, 4097));
        Assert.True(VirtualFree(block, 0, 0x8000));
        Assert.False(AmdLog.Readable(block, 16));
        Assert.False(AmdLog.Readable(IntPtr.Zero, 16));
        IntPtr closed = VirtualAlloc(IntPtr.Zero, 4096, 0x3000, 1); // there, but nobody may read it
        Assert.False(AmdLog.Readable(closed, 16));
        VirtualFree(closed, 0, 0x8000);
    }

    /// <summary>A card as the library makes it, only without a driver behind it.</summary>
    [Fact]
    public void A_card_whose_block_is_gone_is_not_asked()
    {
        const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        var type = typeof(LibreHardwareMonitor.Hardware.Computer).Assembly.GetType("LibreHardwareMonitor.Hardware.Gpu.AmdGpu")!;
        var card = (LibreHardwareMonitor.Hardware.IHardware)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type);
        GC.SuppressFinalize(card);
        Assert.True(AmdLog.Readable(card)); // no log was started: the library reads nothing there
        IntPtr block = VirtualAlloc(IntPtr.Zero, 65536, 0x3000, 4);
        var output = type.GetField("_adlPMLogStartOutput", any)!;
        object value = Activator.CreateInstance(output.FieldType)!;
        output.FieldType.GetField("pLoggingAddress", any)!.SetValue(value, block);
        output.SetValue(card, value);
        type.GetField("_pmLogStarted", any)!.SetValue(card, true);
        Assert.True(AmdLog.Readable(card));
        VirtualFree(block, 0, 0x8000);
        Assert.False(AmdLog.Readable(card));
    }

    [Fact]
    public void Seven_means_usb_for_the_library() => Assert.Contains("usb", ((DiskInfoToolkit.Enums.Interop.StorageBusType)7).ToString(), StringComparison.OrdinalIgnoreCase);
    [Theory]
    [InlineData(7, null, true)] // a stick
    [InlineData(7, 0.0, true)]
    [InlineData(7, 34.0, false)] // an external SSD or hard disk that answers
    [InlineData(11, null, false)] // SATA
    [InlineData(17, 45.0, false)]
    public void Sticks_without_a_temperature_are_left_alone(int bus, double? temperature, bool alone) => Assert.Equal(alone, LhmSource.LeaveAlone(bus, temperature));

    /// <returns>Seconds at which the card is opened anew.</returns>
    private static List<int> Opened(int seconds, Func<int, bool> lost)
    {
        var card = new LostCard();
        return Enumerable.Range(0, seconds).Where(s => card.OpenAnew(lost(s), TimeSpan.FromSeconds(1000 + s))).ToList();
    }

    [Fact]
    public void A_card_that_is_there_is_never_opened_anew() => Assert.Empty(Opened(3600, _ => false));

    [Fact]
    public void After_a_restart_of_the_driver_it_is_opened_once() => Assert.Equal([105], Opened(600, s => s is >= 100 and <= 105));

    [Fact]
    public void A_driver_that_does_not_come_back_is_asked_seldom() => Assert.Equal([15, 45, 75, 105], Opened(120, s => s >= 10));

    [Fact]
    public void A_second_restart_is_treated_like_the_first() => Assert.Equal([15, 305], Opened(600, s => s is >= 10 and <= 15 or >= 300 and <= 305));
}
