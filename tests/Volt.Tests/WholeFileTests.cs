using Volt.Core.Files;
using Volt.Storage;
using Volt.Windows.Latency;
using Volt.Windows.Space;

namespace Volt.Tests;

/// <summary>What people have saved before is only replaced by something whole, and two Volts at once do not get in each other's way.</summary>
public class WholeFileTests
{
    [Fact]
    public void The_old_file_stays_when_saving_breaks_off()
    {
        using var dir = new TempDir();
        string path = Path.Combine(dir.Path, "report.html");
        File.WriteAllText(path, "the old one");
        Assert.Throws<IOException>(() => WholeFile.Write(path, to => { to.Write(new byte[100_000]); throw new IOException("no room"); }));
        Assert.Equal("the old one", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFiles(dir.Path)); // and no stump beside it
        WholeFile.Text(path, "новый", mark: true);
        Assert.Equal("новый", File.ReadAllText(path));
        Assert.Equal(0xEF, File.ReadAllBytes(path)[0]);
        WholeFile.Text(Path.Combine(dir.Path, "new.txt"), "a");
        Assert.Equal((byte)'a', Assert.Single(File.ReadAllBytes(Path.Combine(dir.Path, "new.txt"))));
        Assert.Equal(2, Directory.GetFiles(dir.Path).Length);
    }

    [Fact]
    public void A_file_that_must_not_be_written_or_is_open_stays()
    {
        using var dir = new TempDir();
        string path = Path.Combine(dir.Path, "table.csv");
        File.WriteAllText(path, "mine");
        File.SetAttributes(path, FileAttributes.ReadOnly);
        Assert.Throws<UnauthorizedAccessException>(() => WholeFile.Text(path, "x"));
        File.SetAttributes(path, FileAttributes.Normal);
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read)) Assert.ThrowsAny<Exception>(() => WholeFile.Text(path, "x")); // as Excel holds it
        Assert.Equal("mine", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFiles(dir.Path));
    }

    [Fact]
    public void One_at_a_time()
    {
        string what = Guid.NewGuid().ToString("N");
        using (var first = OnlyOnce.Take("other" + what, what))
        {
            Assert.NotNull(first);
            Assert.Null(OnlyOnce.Take(what.ToUpperInvariant()));
            Assert.Null(OnlyOnce.Take("free" + what, what));
            OnlyOnce.Take("free" + what)!.Dispose(); // what it got before the refusal is free again
        }
        OnlyOnce.Take(what, what)!.Dispose();
    }

    /// <summary>A second Volt cleared the growing copy away, because it looked like one that had been cut off.</summary>
    [Fact]
    public void A_move_that_goes_on_is_not_tidied_up_by_others()
    {
        using var dir = new TempDir();
        string source = Path.Combine(dir.Path, "models"), target = Path.Combine(dir.Path, "other", "models");
        Directory.CreateDirectory(source);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllText(Path.Combine(source, "a.txt"), "alpha");
        FolderMover.AllowSameDrive = true;
        string? said = null;
        FolderMover.BeforeSwap = () => said = Assert.Throws<MoveException>(() => FolderMover.Recover(source, target)).Key;
        try { FolderMover.Move(source, target, default); } finally { FolderMover.BeforeSwap = null; }
        Assert.Equal("elsewhere", said);
        Assert.True(FolderMover.Recover(source, target));
        Assert.Null(FolderMover.Restore(source, target, default).Leftover);
        Assert.Equal("alpha", File.ReadAllText(Path.Combine(source, "a.txt")));
    }

    [Theory]
    [InlineData("Volt_BlackBox", true)] // of an older version
    [InlineData("Volt_BlackBox_111", true)]
    [InlineData("Volt_BlackBox_222", false)]
    [InlineData("Volt_DiskUse_111", true)]
    [InlineData("Volt_111", false)] // PresentMon has a rule of its own
    [InlineData("Volt_BlackBox_notes", false)]
    [InlineData("NT Kernel Logger", false)]
    public void Only_traces_nobody_owns_any_more_are_ended(string name, bool ended) => Assert.Equal(ended, OwnTraces.IsLeftOver(name, pid => pid == 222));

    [Fact]
    public void A_log_of_somebody_else_is_not_written_over()
    {
        using var dir = new TempDir();
        string path = CrashLog.PathFor(dir.Path, 1);
        File.WriteAllText(path, "recorded with something else");
        Assert.Throws<IOException>(() => new CrashLog(path));
        Assert.Equal("recorded with something else", File.ReadAllText(path));
        File.Delete(path);
        new CrashLog(path).Dispose();
        new CrashLog(path).Dispose(); // the own one may be used again
    }

    // ---- page file ----
    [Theory]
    [InlineData(4096, 8192, 20000, 4096, 8192)]
    [InlineData(4096, 8192, 6000, 4096, 6000)] // Windows refused the whole when only the maximum did not fit
    [InlineData(4096, 8192, 4000, null, null)]
    public void A_page_file_gets_what_fits(int initial, int maximum, int room, int? a, int? b) => Assert.Equal(a is null ? null : (a.Value, b!.Value), Volt.Windows.Optimization.PageFile.Fit(initial, maximum, room));

    [Fact]
    public void After_a_refusal_it_is_said_whether_anything_has_changed()
    {
        Volt.Windows.Optimization.PageFileState S(bool automatic, params Volt.Windows.Optimization.PageFileEntry[] e) { var s = new Volt.Windows.Optimization.PageFileState { AutomaticAllDrives = automatic }; s.Settings.AddRange(e); return s; }
        Volt.Windows.Optimization.PageFileEntry c = new(@"C:\pagefile.sys", 4096, 8192), d = new(@"D:\pagefile.sys", 0, 0);
        Assert.True(Volt.Windows.Optimization.PageFile.Same(S(false, c, d), S(false, d, c with { Path = @"c:\pagefile.sys" })));
        Assert.False(Volt.Windows.Optimization.PageFile.Same(S(false, c), S(false)));
        Assert.False(Volt.Windows.Optimization.PageFile.Same(S(true), S(false, c)));
        string same = Volt.Desktop.ViewModels.OptimizationViewModel.Refused(new(true, new Exception("no."))), half = Volt.Desktop.ViewModels.OptimizationViewModel.Refused(new(false, new Exception("no.")));
        Assert.Contains("(no)", same);
        Assert.NotEqual(same, half);
        Assert.Contains("Nothing has been changed", Volt.Core.Localization.Localizer.Load("en")["opt.pf.refused"]);
    }
}
