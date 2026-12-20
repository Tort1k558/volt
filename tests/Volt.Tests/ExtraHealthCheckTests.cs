using Volt.Windows.Inventory;

namespace Volt.Tests;

public class ExtraHealthCheckTests
{
    [Fact]
    public void Extra_checks_are_included_and_failures_are_isolated()
    {
        Func<IEnumerable<HealthItem>> ok = () => [new HealthItem("graphics", "rebar.on", HealthLevel.Ok, "GPU")];
        Func<IEnumerable<HealthItem>> broken = () => throw new InvalidOperationException();
        HealthCheck.ExtraChecks.Add(ok);
        HealthCheck.ExtraChecks.Add(broken);
        try
        {
            var items = HealthCheck.Run(new Volt.Core.Model.ConfigSnapshot(), [], []);
            Assert.Contains(items, i => i.Key == "rebar.on");
        }
        finally
        {
            HealthCheck.ExtraChecks.Remove(ok);
            HealthCheck.ExtraChecks.Remove(broken);
        }
    }

    [Fact]
    public void Resizable_bar_query_never_throws()
    {
        var adapter = Volt.Gpu.GpuDevice.Enumerate().FirstOrDefault();
        if (adapter is not null) _ = Volt.Gpu.GpuFeatures.ResizableBar(adapter);
    }
}
