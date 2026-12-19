using Volt.Desktop.Services;

namespace Volt.Tests;

public class AutostartTests
{
    [Fact]
    public void User_autostart_is_written_and_removed()
    {
        var before = Autostart.Current();
        if (before == AutostartMode.Elevated) return; // never touch a real elevated setup from tests
        try
        {
            Autostart.Set(AutostartMode.User, elevated: false);
            Assert.Equal(AutostartMode.User, Autostart.Current());
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run")!;
            Assert.Contains(Autostart.MinimizedArgument, (string)key.GetValue("Volt")!);
            Autostart.Set(AutostartMode.Off, elevated: false);
            Assert.Equal(AutostartMode.Off, Autostart.Current());
            Assert.Throws<UnauthorizedAccessException>(() => Autostart.Set(AutostartMode.Elevated, elevated: false));
        }
        finally
        {
            Autostart.Set(before, elevated: false);
        }
    }
}
