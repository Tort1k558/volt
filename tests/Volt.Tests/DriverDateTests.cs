using Volt.Core.Model;
using Volt.Windows.Inventory;

namespace Volt.Tests;

public class DriverDateTests
{
    [Theory]
    [InlineData("20060621000000.******+***", "2006-06-21")]
    [InlineData("20261117000000.******+***", "2026-11-17")]
    [InlineData("", "")]
    [InlineData("unknown!", "")]
    public void The_day_is_taken_as_it_stands(string raw, string day) => Assert.Equal(day, DriverDates.Day(raw));

    private static List<string> Judge(GpuInfo gpu)
    {
        var items = new List<HealthItem>();
        HealthCheck.GpuDriverAge(new ConfigSnapshot { Gpus = [gpu] }, items);
        return items.Select(i => $"{i.Key} {i.Level}").ToList();
    }

    /// <summary>After installing Windows anew; Volt said "driver of 2006-06-21, about 238 months old".</summary>
    [Fact]
    public void A_missing_graphics_driver_is_called_missing_and_not_old()
    {
        Assert.Equal(["gpudriver.none Problem"], Judge(new() { Name = "Microsoft Basic Display Adapter", DriverDate = "2006-06-21", BasicDriver = true }));
        Assert.Empty(Judge(new() { Name = "Microsoft Hyper-V Video", DriverDate = "2006-06-21" }));
        Assert.Equal(["gpudriver.old Info"], Judge(new() { Name = "Card", DriverDate = "2020-01-01" }));
        Assert.Equal(["gpudriver.recent Ok"], Judge(new() { Name = "Card", DriverDate = DateTime.UtcNow.AddDays(-30).ToString("yyyy-MM-dd") }));
    }
}
