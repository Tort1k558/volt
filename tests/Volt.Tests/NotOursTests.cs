using Volt.Desktop.Services;
using Volt.Storage;
using Volt.Windows.Recovery;

namespace Volt.Tests;

/// <summary>Files that only look like Volt's own. Found when every place was listed where Volt deletes something.</summary>
public class NotOursTests
{
    /// <summary>The folder for the data can be any folder of the user.</summary>
    [Fact]
    public void Logs_of_others_in_the_chosen_folder_stay()
    {
        using var dir = new TempDir();
        string[] theirs = ["recording-notes.log", "recording-20261224.log", "recording-.log"];
        foreach (string f in theirs) File.WriteAllText(Path.Combine(dir.Path, f), "mine");
        string left = Path.Combine(dir.Path, "recording-77.log");
        using (var log = new FileStream(left, FileMode.Create)) log.SetLength(256 << 10); // what a Volt that was cut off leaves behind
        using (var db = VoltDatabase.Open(dir.Path)) db.RecoverInterrupted();
        Assert.All(theirs, f => Assert.Equal("mine", File.ReadAllText(Path.Combine(dir.Path, f))));
        Assert.False(File.Exists(left));
    }

    [Fact]
    public void A_folder_of_the_same_name_is_not_emptied()
    {
        using var dir = new TempDir();
        string folder = Path.Combine(dir.Path, "blackbox");
        Directory.CreateDirectory(Path.Combine(folder, "flights"));
        foreach (string f in new[] { "120000123.etl", "holiday.etl", "notes.txt", @"flights\a.txt" }) File.WriteAllText(Path.Combine(folder, f), "x");
        BlackBox.Clear(folder);
        Assert.Equal(["a.txt", "holiday.etl", "notes.txt"], Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        string own = Path.Combine(dir.Path, "own");
        Directory.CreateDirectory(own);
        File.WriteAllText(Path.Combine(own, "120000123.etl"), "x");
        BlackBox.Clear(own);
        Assert.False(Directory.Exists(own));
    }

    [Fact]
    public void A_file_that_appears_while_saving_is_not_deleted()
    {
        using var dir = new TempDir();
        string image = Path.Combine(dir.Path, "image.bin"), to = Path.Combine(dir.Path, "to");
        File.WriteAllBytes(image, new byte[4096]);
        using var recovery = new FileRecovery(image) { Create = path => { File.WriteAllText(path, "of another program"); return new FileStream(path, FileMode.CreateNew, FileAccess.Write); } };
        var r = recovery.Restore([new() { Name = "a.txt", Size = 100, Source = LostSource.FileTable, State = LostState.Whole, Blocks = new MemorySource(new byte[100]), Extents = [new(0, 100)] }], to, true, null, default);
        Assert.Equal(1, r.Failed);
        Assert.Equal("of another program", File.ReadAllText(Path.Combine(to, "a.txt")));
    }
}
