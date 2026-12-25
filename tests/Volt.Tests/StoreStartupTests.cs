using Microsoft.Win32;
using Volt.Windows.Optimization;

namespace Volt.Tests;

public class StoreStartupTests
{
    [Fact]
    public void Apps_from_the_store_are_listed_and_switched_like_task_manager_does()
    {
        string root = @"Software\Volt.Tests\" + Guid.NewGuid().ToString("N");
        try
        {
            void Put(string family, string task, int state) { using var k = Registry.CurrentUser.CreateSubKey($@"{root}\{family}\{task}"); k.SetValue("State", state); }
            Put("Chat_abc", "ChatStart", 2);
            Put("Phone_abc", "Phone.Start", 1);
            Put("Never_abc", "Asked", 0);
            Put("Policy_abc", "Set", 4);
            Put("Removed_abc", "Gone", 2);
            using (var k = Registry.CurrentUser.CreateSubKey($@"{root}\Chat_abc\Other")) k.SetValue("Something", 1);
            var names = new Dictionary<string, string> { ["Chat_abc"] = "Chat", ["Phone_abc"] = "Phone", ["Never_abc"] = "Never", ["Policy_abc"] = "Policy" };
            var items = StartupManager.ReadPackaged(root, names).OrderBy(i => i.DisplayName).ToList();
            Assert.Equal([("Chat", true), ("Phone", false)], items.Select(i => (i.DisplayName, i.Enabled)));

            StartupManager.SetEnabled(items[0], false);
            StartupManager.SetEnabled(items[1], true);
            Assert.Equal([("Chat", false), ("Phone", true)], StartupManager.ReadPackaged(root, names).OrderBy(i => i.DisplayName).Select(i => (i.DisplayName, i.Enabled)));
            using var chat = Registry.CurrentUser.OpenSubKey($@"{root}\Chat_abc\ChatStart")!;
            Assert.Equal((RegistryValueKind.DWord, RegistryValueKind.QWord), (chat.GetValueKind("State"), chat.GetValueKind("LastDisabledTime")));
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(root, throwOnMissingSubKey: false); }
    }

    [Fact]
    public void Reading_never_throws() => _ = StartupManager.Read();
}
