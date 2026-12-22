using Volt.Core.Analysis;

namespace Volt.Tests;

public class DriverDelaysTests
{
    [Fact]
    public void One_long_call_does_not_make_a_culprit()
    {
        var v = DriverDelays.Judge([new("ndis.sys", 2400, 1, 1), new("dxgkrnl.sys", 180, 0, 0)], 120);
        Assert.Equal(("rare", "ndis.sys"), (v.Kind, v.Culprit));
    }

    [Fact]
    public void Repeated_long_calls_do() => Assert.Equal(("bad", "ndis.sys", 9L), DriverDelays.Judge([new("ndis.sys", 2400, 12, 9), new("storport.sys", 5000, 1, 1)], 120) is var v ? (v.Kind, v.Culprit, v.Times) : default);

    [Theory]
    [InlineData(30, "warn")]
    [InlineData(300, "ok")] // four calls of half a millisecond in five minutes are nothing
    public void The_same_number_means_less_over_a_longer_time(double seconds, string kind) => Assert.Equal(kind, DriverDelays.Judge([new("x.sys", 700, 4, 0)], seconds).Kind);

    [Fact]
    public void A_quiet_pc_is_fine() => Assert.Equal(("ok", 210d), DriverDelays.Judge([new("x.sys", 210, 0, 0)], 30) is var v ? (v.Kind, v.MaxUs) : default);

    [Theory]
    [InlineData("nvlddmkm.sys", "graphics")]
    [InlineData("NDIS.sys", "network")]
    [InlineData("stornvme.sys", "storage")]
    [InlineData("HDAudBus.sys", "audio")]
    [InlineData("USBXHCI.SYS", "usb")]
    [InlineData("ACPI.sys", "power")]
    [InlineData("ntoskrnl.exe", "windows")]
    [InlineData("something.sys", "other")]
    public void The_advice_follows_the_kind_of_driver(string driver, string kind) => Assert.Equal(kind, DriverDelays.KindOf(driver));
}
