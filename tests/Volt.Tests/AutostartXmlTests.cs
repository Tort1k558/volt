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
        // From 7 on Windows gives less processor time and holds requests to the drive back.
        Assert.InRange(int.Parse(doc.Descendants(ns + "Priority").Single().Value), 4, 6);
    }

    [Fact]
    public void What_the_task_scheduler_took_away_is_given_back()
    {
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        var before = me.PriorityClass;
        int io = Volt.Windows.TaskPriority.Drive(), low = 1, normal = 2;
        try
        {
            me.PriorityClass = System.Diagnostics.ProcessPriorityClass.BelowNormal;
            Assert.Equal(0, Volt.Windows.TaskPriority.NtSetInformationProcess(me.Handle, 33, ref normal, 4));
            Assert.False(Volt.Windows.TaskPriority.Restore()); // only the processor: somebody wanted it so
            Assert.Equal(0, Volt.Windows.TaskPriority.NtSetInformationProcess(me.Handle, 33, ref low, 4));
            Assert.True(Volt.Windows.TaskPriority.Restore());
            me.Refresh();
            Assert.Equal((System.Diagnostics.ProcessPriorityClass.Normal, 2), (me.PriorityClass, Volt.Windows.TaskPriority.Drive()));
            Assert.False(Volt.Windows.TaskPriority.Restore());
        }
        finally
        {
            me.PriorityClass = before;
            if (io >= 0) Volt.Windows.TaskPriority.NtSetInformationProcess(me.Handle, 33, ref io, 4);
        }
    }
}
