using Volt.Windows.Space;

namespace Volt.Tests;

/// <summary>What a program saves in the last moment before the original is deleted must not be deleted with it.</summary>
public class MoveGapTests
{
    private static void With(Action<string, string> test)
    {
        string root = Directory.CreateTempSubdirectory("volt-gap").FullName, source = Path.Combine(root, "models"), target = Path.Combine(root, "other", "models");
        Directory.CreateDirectory(Path.Combine(source, "inner"));
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var data = new byte[3_000_001]; // more than one portion, and no whole number of sectors
        new Random(1).NextBytes(data);
        File.WriteAllBytes(Path.Combine(source, "inner", "big.bin"), data);
        File.WriteAllBytes(Path.Combine(source, "empty.bin"), []);
        File.WriteAllText(Path.Combine(source, "small.txt"), "one");
        FolderMover.AllowSameDrive = true;
        try { test(source, target); }
        finally
        {
            FolderMover.BeforeSwap = null;
            FolderMover.AllowSameDrive = false;
            if (FolderMover.IsLink(source)) Directory.Delete(source);
            Directory.Delete(root, true);
        }
    }

    [Theory]
    [InlineData("new.txt")]
    [InlineData("small.txt")]
    public void A_file_saved_in_the_last_moment_stops_the_move(string name) => With((source, target) =>
    {
        FolderMover.BeforeSwap = () => File.WriteAllText(Path.Combine(source, name), "saved just now");
        Assert.Equal("changed", Assert.Throws<MoveException>(() => FolderMover.Move(source, target, default)).Key);
        Assert.False(FolderMover.IsLink(source));
        Assert.Equal("saved just now", File.ReadAllText(Path.Combine(source, name)));
        Assert.Equal(3_000_001, new FileInfo(Path.Combine(source, "inner", "big.bin")).Length);
        Assert.False(Directory.Exists(target));
        Assert.False(FolderMover.Unfinished(source, target));
    });

    [Fact]
    public void A_file_saved_in_the_last_moment_stops_the_way_back() => With((source, target) =>
    {
        FolderMover.Move(source, target, default);
        FolderMover.BeforeSwap = () => File.WriteAllText(Path.Combine(source, "small.txt"), "saved through the link");
        Assert.Equal("changed", Assert.Throws<MoveException>(() => FolderMover.Restore(source, target, default)).Key);
        Assert.True(FolderMover.IsLink(source));
        Assert.Equal("saved through the link", File.ReadAllText(Path.Combine(source, "small.txt")));
        Assert.False(FolderMover.Unfinished(source, target));
        FolderMover.BeforeSwap = null;
        FolderMover.Restore(source, target, default); // and a second try works
        Assert.False(FolderMover.IsLink(source));
        Assert.Equal("saved through the link", File.ReadAllText(Path.Combine(source, "small.txt")));
        Assert.False(Directory.Exists(target));
    });

    /// <summary>Hugging Face fills its folder with links; the button for the move stood there and then refused.</summary>
    [Fact]
    public void What_cannot_be_moved_is_known_before_it_is_offered() => With((source, target) =>
    {
        Assert.Equal("", FolderMover.Obstacle(source));
        string link = Path.Combine(source, "inner", "link");
        FolderMover.CreateJunction(link, Path.GetDirectoryName(target)!);
        try { Assert.Equal("links", FolderMover.Obstacle(source)); }
        finally { Directory.Delete(link); }
        Assert.Equal("missing", FolderMover.Obstacle(source + "-not-there"));
        var advice = new Volt.Desktop.ViewModels.SpaceAdvice(new("models", "Hugging Face", source, 1L << 30, Obstacle: "links"), null!);
        Assert.False(advice.CanMove);
        Assert.False(advice.NoTarget);
        Assert.False(advice.HasAction);
        Assert.Contains("HF_HOME", advice.Text);
    });
}
