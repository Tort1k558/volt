using Volt.Windows.Space;

namespace Volt.Tests;

/// <summary>What a power cut can leave behind while a folder is moved. Every state is built by hand.</summary>
public sealed class InterruptedMoveTests : IDisposable
{
    private readonly TempDir _temp = new();
    private string Source => Path.Combine(_temp.Path, "models");
    private string Old => Source + FolderMover.OldSuffix;
    private string Back => Source + ".volt-back";
    private string Target => Path.Combine(_temp.Path, "other", "models");
    private string Partial => Target + FolderMover.PartialSuffix;
    private static readonly DateTime Written = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    public InterruptedMoveTests() => Directory.CreateDirectory(Path.GetDirectoryName(Target)!);

    public void Dispose()
    {
        if (FolderMover.IsLink(Source)) Directory.Delete(Source);
        _temp.Dispose();
    }

    private static void Fill(string folder, params string[] names)
    {
        foreach (string n in names.Length > 0 ? names : ["a.txt", @"sub\b.txt", "c.txt"])
        {
            string file = Path.Combine(folder, n);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "content of " + n);
            File.SetLastWriteTimeUtc(file, Written);
        }
    }

    private void AssertComplete()
    {
        foreach (string n in new[] { "a.txt", @"sub\b.txt", "c.txt" }) Assert.Equal("content of " + n, File.ReadAllText(Path.Combine(Source, n)));
    }

    private void AssertNothingElse(bool moved)
    {
        Assert.False(Directory.Exists(Old) || Directory.Exists(Back) || Directory.Exists(Partial));
        Assert.Equal(moved, Directory.Exists(Target));
    }

    [Fact]
    public void The_only_complete_copy_is_never_taken_for_an_unfinished_one()
    {
        // The link is there and the original half deleted, but the new name of the copy had not reached the other drive.
        FolderMover.CreateJunction(Source, Target);
        Fill(Partial);
        Fill(Old, "c.txt");
        Assert.True(FolderMover.Recover(Source, Target));
        AssertComplete();
        AssertNothingElse(moved: true);
    }

    [Fact]
    public void An_empty_folder_in_place_of_the_link_does_not_hide_the_original()
    {
        Directory.CreateDirectory(Source);
        Fill(Old);
        Fill(Target);
        Assert.False(FolderMover.Recover(Source, Target));
        AssertComplete();
        AssertNothingElse(moved: false);
    }

    [Fact]
    public void A_half_deleted_original_does_not_come_back_as_if_it_were_whole()
    {
        Fill(Old, "c.txt");
        Fill(Target);
        Assert.True(FolderMover.Recover(Source, Target));
        AssertComplete();
        AssertNothingElse(moved: true);
    }

    [Fact]
    public void A_second_complete_copy_does_not_stay_behind_unnoticed()
    {
        Fill(Source);
        Fill(Target);
        Assert.False(FolderMover.Recover(Source, Target));
        AssertComplete();
        AssertNothingElse(moved: false);
    }

    [Fact]
    public void Bringing_back_is_finished_when_the_link_is_already_gone()
    {
        Fill(Back);
        Fill(Target);
        Assert.False(FolderMover.Recover(Source, Target));
        AssertComplete();
        AssertNothingElse(moved: false);
    }

    [Fact]
    public void What_exists_only_on_the_other_drive_is_not_deleted()
    {
        Fill(Source);
        Fill(Target);
        Fill(Target, "added later.txt");
        Assert.False(FolderMover.Recover(Source, Target));
        Assert.True(File.Exists(Path.Combine(Target, "added later.txt")));
        AssertComplete();
    }

    [Fact]
    public void A_folder_a_program_has_created_meanwhile_is_not_mixed_up()
    {
        Fill(Source, "new.txt");
        Fill(Old);
        Assert.Equal("leftover", Assert.Throws<MoveException>(() => FolderMover.Recover(Source, Target)).Key);
        Assert.True(File.Exists(Path.Combine(Source, "new.txt")) && File.Exists(Path.Combine(Old, "a.txt")));
    }

    [Fact]
    public void While_the_other_drive_is_not_connected_nothing_is_touched()
    {
        FolderMover.CreateJunction(Source, Target);
        Fill(Old, "c.txt");
        Assert.True(FolderMover.Recover(Source, Target));
        Assert.True(FolderMover.IsLink(Source) && File.Exists(Path.Combine(Old, "c.txt")));
    }
}
