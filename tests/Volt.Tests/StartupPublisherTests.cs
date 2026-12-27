using System.IO;
using Volt.Windows.Optimization;

namespace Volt.Tests;

public class StartupPublisherTests
{
    /// <summary>A script started by PowerShell was listed as a program of Microsoft, and a harmful one would have been, too.</summary>
    [Theory]
    [InlineData(@"""C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe"" -WindowStyle Hidden -File C:\x\y.ps1", "powershell")]
    [InlineData(@"C:\Windows\System32\cmd.exe /c start something", "cmd")]
    [InlineData(@"C:\Windows\System32\WScript.exe ""C:\x\y.vbs""", "wscript")]
    [InlineData(@"C:\Users\Anna\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup\update.vbs", "wscript")]
    [InlineData(@"C:\Users\Anna\Startup\go.bat", "cmd")]
    [InlineData(@"rundll32.exe C:\x\y.dll,Start", "rundll32")]
    [InlineData(@"""C:\Program Files\Steam\steam.exe"" -silent", "")]
    [InlineData(@"C:\Windows\System32\SecurityHealthSystray.exe", "")]
    [InlineData("", "")]
    public void What_only_runs_others_is_known(string command, string through) => Assert.Equal(through, StartupManager.ThroughOf(command));

    [Fact]
    public void The_publisher_of_a_runner_is_not_the_one_of_the_script()
    {
        string system = Environment.SystemDirectory;
        Assert.Equal("", StartupManager.PublisherOf($"\"{Path.Combine(system, "cmd.exe")}\" /c x"));
        Assert.Contains("Microsoft", StartupManager.PublisherOf($"\"{Path.Combine(system, "notepad.exe")}\""));
    }
}
