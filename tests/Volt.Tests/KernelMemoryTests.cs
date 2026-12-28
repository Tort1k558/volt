using System.Buffers.Binary;
using System.Text;
using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>32 GB full after three hours, and no program holds them (superuser.com/questions/1909130): a driver did.</summary>
public class KernelMemoryTests
{
    private const long GB = 1L << 30;

    [Theory]
    [InlineData(1.0, 24, true, false)]
    [InlineData(3.0, 24, false, false)] // seen on a sound PC with virtual machines
    [InlineData(6.0, 32, true, true)]
    [InlineData(9.0, 32, false, true)]
    [InlineData(5.0, 128, true, false)]
    public void Only_far_more_than_usual_is_reported(double gb, int ram, bool resident, bool expected) => Assert.Equal(expected, KernelMemory.TooMuch((long)(gb * GB), ram * GB, resident));

    [Fact]
    public void Marks_are_read_with_their_bytes()
    {
        var data = new byte[8 + 80];
        BinaryPrimitives.WriteInt32LittleEndian(data, 2);
        foreach (var (at, tag, paged, resident) in new[] { (8, "EtwD", 5 * GB, 1L), (48, "Ntfr", 7L, 2 * GB) })
        {
            Encoding.ASCII.GetBytes(tag).CopyTo(data, at);
            BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(at + 16), paged);
            BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(at + 32), resident);
        }
        Assert.Equal([("EtwD", 5 * GB), ("Ntfr", 7L)], KernelMemory.Parse(data, resident: false));
        Assert.Equal([("EtwD", 1L), ("Ntfr", 2 * GB)], KernelMemory.Parse(data, resident: true));
    }

    [Fact]
    public void A_mark_counts_only_inside_of_an_instruction()
    {
        byte[] text = [.. new byte[50], .. "xxAcrlxx"u8, .. new byte[50]], code = [.. new byte[50], 0x41, 0xB8, .. "Acrl"u8, .. new byte[50]], stack = [.. new byte[9], 0xC7, 0x44, 0x24, 0x20, .. "Acrl"u8];
        Assert.False(KernelMemory.Uses(text, "Acrl"));
        Assert.True(KernelMemory.Uses(code, "Acrl"));
        Assert.True(KernelMemory.Uses(stack, "Acrl"));
        Assert.False(KernelMemory.Uses([], "Acrl"));
    }

    [Fact]
    public void What_is_known_decides_the_words()
    {
        static HealthItem Of(string tag, params string[] drivers) { var l = new List<HealthItem>(); HealthCheck.Hoard(l, new(6 * GB, true, tag, drivers)); return Assert.Single(l); }
        Assert.Equal("kernel.driver", Of("Acrl", "acrl.sys (Maker)").Key);
        Assert.Equal("kernel.tag", Of("EtwD").Key);
        Assert.Equal("kernel.high", Of("").Key);
        var none = new List<HealthItem>();
        HealthCheck.Hoard(none, null);
        Assert.Empty(none);
    }
}
