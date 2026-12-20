using Volt.Desktop.Services;

namespace Volt.Tests;

public class ElevatedLauncherTests
{
    [Fact]
    public void Launcher_task_is_on_demand_with_highest_privileges()
    {
        var doc = System.Xml.Linq.XDocument.Parse(ElevatedLauncher.TaskXml(@"C:\Volt & Co\Volt.exe", @"PC\user").TrimStart());
        System.Xml.Linq.XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        Assert.Empty(doc.Descendants(ns + "Triggers").Single().Elements());
        Assert.Equal("true", doc.Descendants(ns + "AllowStartOnDemand").Single().Value);
        Assert.Equal("HighestAvailable", doc.Descendants(ns + "RunLevel").Single().Value);
        Assert.Equal(@"C:\Volt & Co\Volt.exe", doc.Descendants(ns + "Command").Single().Value);
    }

    [Fact]
    public void Always_admin_is_on_by_default() => Assert.True(new AppSettings().AlwaysAdmin);
}
