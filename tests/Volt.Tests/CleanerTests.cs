using System.Diagnostics;
using Volt.Windows.Cleanup;

namespace Volt.Tests;

public class CleanerTests
{
    private static string Make(string dir, string name, int bytes, DateTime? modified = null)
    {
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, name);
        File.WriteAllBytes(path, new byte[bytes]);
        if (modified is { } m) { File.SetCreationTimeUtc(path, m); File.SetLastWriteTimeUtc(path, m); }
        return path;
    }

    [Fact]
    public void Cleans_only_old_files_inside_the_root_and_skips_files_in_use()
    {
        using var temp = new TempDir();
        string root = Path.Combine(temp.Path, "cache");
        var old = DateTime.UtcNow.AddDays(-3);
        string a = Make(root, "a.tmp", 1000, old);
        string b = Make(Path.Combine(root, "sub"), "b.tmp", 2000, old);
        string fresh = Make(root, "fresh.tmp", 500);
        string locked = Make(root, "locked.tmp", 300, old);
        string outside = Make(Path.Combine(temp.Path, "keep"), "important.doc", 4000, old);

        var category = new CleanCategory("test", [root], MinAgeHours: 24);
        var estimate = SystemCleaner.Analyze([category], elevated: false).Single();
        Assert.Equal(3, estimate.Files);
        Assert.Equal(3300, estimate.Bytes);

        Directory.SetCreationTimeUtc(Path.Combine(root, "sub"), old);
        CleanResult result;
        using (File.Open(locked, FileMode.Open, FileAccess.Read, FileShare.None))
            result = SystemCleaner.Clean([category]);

        Assert.False(File.Exists(a));
        Assert.False(File.Exists(b));
        Assert.True(File.Exists(fresh), "files younger than the age limit are kept");
        Assert.True(File.Exists(locked), "files in use are skipped, not forced");
        Assert.True(File.Exists(outside));
        Assert.Equal(2, result.Deleted);
        Assert.Equal(1, result.Skipped);
        Assert.Equal(3000, result.FreedBytes);
        Assert.True(Directory.Exists(root), "the category folder itself is kept");
        Assert.False(Directory.Exists(Path.Combine(root, "sub")), "emptied subfolders are removed");
    }

    [Fact]
    public void Never_follows_a_junction_out_of_the_root()
    {
        using var temp = new TempDir();
        string root = Path.Combine(temp.Path, "cache");
        string target = Path.Combine(temp.Path, "documents");
        string precious = Make(target, "precious.txt", 100, DateTime.UtcNow.AddDays(-10));
        Directory.CreateDirectory(root);
        string junction = Path.Combine(root, "link");
        using (var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junction}\" \"{target}\"") { CreateNoWindow = true, UseShellExecute = false })!)
            p.WaitForExit();
        Assert.True(Directory.Exists(junction), "test setup: junction was not created");

        var category = new CleanCategory("test", [root]);
        Assert.Equal(0, SystemCleaner.Analyze([category], elevated: false).Single().Files);
        SystemCleaner.Clean([category]);
        Assert.True(File.Exists(precious));
    }

    [Fact]
    public void Pattern_and_missing_roots_are_handled()
    {
        using var temp = new TempDir();
        string root = Path.Combine(temp.Path, "explorer");
        Make(root, "thumbcache_256.db", 10);
        Make(root, "iconcache_256.db", 10);
        var category = new CleanCategory("thumbs", [root, Path.Combine(temp.Path, "missing")], "thumbcache_*.db", Recursive: false);
        var e = SystemCleaner.Analyze([category], elevated: false).Single();
        Assert.Equal(1, e.Files);
    }

    [Fact]
    public void Admin_only_category_is_reported_as_blocked_without_rights()
    {
        var category = new CleanCategory("admin", [Path.GetTempPath()], NeedsAdmin: true, MinAgeHours: 1e6);
        Assert.Equal("admin", SystemCleaner.Analyze([category], elevated: false).Single().Blocked);
        Assert.Null(SystemCleaner.Analyze([category], elevated: true).Single().Blocked);
    }

    [Fact]
    public void Default_categories_never_include_user_data_or_the_registry()
    {
        var all = SystemCleaner.DefaultCategories();
        foreach (var c in all)
            foreach (string root in c.Roots)
            {
                Assert.DoesNotContain("Cookies", root, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("History", root, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("Prefetch", root, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("Documents", root, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("Login Data", root, StringComparison.OrdinalIgnoreCase);
            }
        Assert.Contains(all, c => c.Id == "usertemp" && c.DefaultOn);
        Assert.Contains(all, c => c.Id == "shadercache" && !c.DefaultOn);
    }

    [Fact]
    public void Files_windows_still_needs_are_left_alone_until_the_restart()
    {
        using var dir = new TempDir();
        string file = Path.Combine(dir.Path, "package.cab");
        File.WriteAllText(file, "x");
        bool pending = true;
        var category = new CleanCategory("t", [dir.Path], NotNow: () => pending);
        Assert.Equal("restart", SystemCleaner.Analyze([category], elevated: true).Single().Blocked);
        Assert.Equal(0, SystemCleaner.Clean([category]).Deleted); // also when the update came between looking and cleaning
        Assert.True(File.Exists(file));
        pending = false;
        Assert.Null(SystemCleaner.Analyze([category], elevated: true).Single().Blocked);
        Assert.Equal(1, SystemCleaner.Clean([category]).Deleted);
        Assert.NotNull(SystemCleaner.DefaultCategories().Single(c => c.Id == "winupdate").NotNow);
    }

    /// <summary>Edge often runs in the background without anybody using it; that kept the cache of every other browser from being cleaned.</summary>
    [Fact]
    public void Only_the_open_browser_is_left_alone()
    {
        string root = Directory.CreateTempSubdirectory("volt-browsers").FullName;
        try
        {
            string edge = Path.Combine(root, "edge"), chrome = Path.Combine(root, "chrome"), missing = Path.Combine(root, "opera");
            foreach (string d in new[] { edge, chrome }) { Directory.CreateDirectory(d); File.WriteAllBytes(Path.Combine(d, "f"), new byte[1000]); }
            var category = new CleanCategory("browsers", [edge, chrome, missing], Owners: new Dictionary<string, string> { [edge] = "msedge", [chrome] = "chrome", [missing] = "opera" });
            CleanEstimate Look(params string[] open) => SystemCleaner.Analyze([category], elevated: false, runs: open.Contains).Single();

            Assert.Equal((2000, null, 0), (Look().Bytes, Look().Blocked, Look().Running.Count));
            var one = Look("msedge", "opera");
            Assert.Equal((1000, null, "msedge"), (one.Bytes, one.Blocked, string.Join(",", one.Running))); // Opera runs, but has nothing here
            Assert.Equal("running:msedge,chrome", Look("msedge", "chrome").Blocked);

            Assert.Equal(0, SystemCleaner.Clean([category], null, runs: _ => true).Deleted);
            Assert.Equal(1, SystemCleaner.Clean([category], null, runs: p => p == "msedge").Deleted);
            Assert.True(File.Exists(Path.Combine(edge, "f")));
            Assert.False(File.Exists(Path.Combine(chrome, "f")));
        }
        finally { Directory.Delete(root, true); }
    }
}
