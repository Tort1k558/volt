using Volt.Windows.Inventory;

namespace Volt.Tests;

public class UnusedListTests
{
    private static readonly DateTime Now = new(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc), Old = Now.AddYears(-1);

    private static SpaceNode Folder(string name, DateTime? at, params SpaceNode[] children)
    {
        var node = new SpaceNode { Name = name, Folder = true, Children = children, Bytes = Math.Max(200 * DiskUsage.MiB, children.Sum(c => c.Bytes)), ActivityUtc = at };
        foreach (var c in children) c.Parent = node;
        return node;
    }

    /// <summary>On the development PC the list began with the file table and parts of Photoshop and Docker.</summary>
    [Fact]
    public void Windows_and_parts_of_programs_are_not_offered_but_whole_games_are()
    {
        var root = Folder(@"C:\", Now,
            new SpaceNode { Name = "$MFT", Bytes = 5000 * DiskUsage.MiB, ActivityUtc = Old },
            Folder("Windows", Now, Folder("WinSxS", Old)),
            Folder("Program Files (x86)", Now, Folder("Editor", Now, Folder("models", Old)),
                Folder("Steam", Old, Folder("steamapps", Old, Folder("common", Old, Folder("Old game", Old), Folder("Played game", Now, Folder("maps", Old)))))),
            Folder("ProgramData", Old),
            Folder("Users", Now, Folder("anna", Now, Folder("Old films", Old), Folder("Windows", Old))));
        var found = new SpaceReport(new(1, 1, 0), root, Now).Unused(180, 100 * DiskUsage.MiB).Select(n => n.Name).Order(StringComparer.Ordinal);
        Assert.Equal(["Old films", "Old game", "Windows"], found);
    }
}
