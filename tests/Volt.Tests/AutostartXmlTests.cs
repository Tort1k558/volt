using Volt.Desktop.Services;

namespace Volt.Tests;

public class AutostartXmlTests
{
    [Fact]
    public void Task_xml_escapes_paths_and_sets_highest_privileges()
    {
        string xml = Autostart.TaskXml(@"C:\Apps & Tools\Volt.exe", @"PC\user");
        var doc = System.Xml.Linq.XDocument.Parse(xml.TrimStart());
        System.Xml.Linq.XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        Assert.Equal(@"C:\Apps & Tools\Volt.exe", doc.Descendants(ns + "Command").Single().Value);
        Assert.Equal("--minimized", doc.Descendants(ns + "Arguments").Single().Value);
        Assert.Equal("HighestAvailable", doc.Descendants(ns + "RunLevel").Single().Value);
        Assert.Equal("PT0S", doc.Descendants(ns + "ExecutionTimeLimit").Single().Value);
    }
}
