using Volt.Windows.Optimization;

namespace Volt.Tests;

public class StartupDisplayTests
{
    [Fact]
    public void Shortcut_extension_is_hidden_but_the_key_name_is_kept()
    {
        var item = new StartupItem { Name = "Voicemeeter (VB-Audio).LNK" };
        Assert.Equal("Voicemeeter (VB-Audio)", item.DisplayName);
        Assert.Equal("Voicemeeter (VB-Audio).LNK", item.Name);
        Assert.Equal("Steam", new StartupItem { Name = "Steam" }.DisplayName);
    }

    [Fact]
    public void Missing_shortcut_gives_empty_target() => Assert.Equal("", StartupManager.ShortcutTarget(@"C:\nope\missing.lnk") is "" or "\"\"" ? "" : "x");
}
