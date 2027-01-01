using System.Security.Cryptography;
using System.Text;
using Volt.Windows.Space;

namespace Volt.Tests;

/// <summary>
/// The backup of a phone may be its only copy. Moves made-up ones for real, from the places Apple uses to another drive and back.
/// Writes into the profile and needs a second drive, so it runs on the servers of GitHub only.
/// </summary>
public class PhoneMoveTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const int Files = 400;

    private static string? OtherDrive()
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return null;
        string system = Path.GetPathRoot(Environment.SystemDirectory)!;
        return DriveInfo.GetDrives().FirstOrDefault(d => d.DriveType == DriveType.Fixed && d.IsReady && d.DriveFormat == "NTFS" && !d.Name.Equals(system, StringComparison.OrdinalIgnoreCase) && d.AvailableFreeSpace > 4L << 30)?.Name;
    }

    /// <summary>As iTunes lays it out: a folder for the device, 256 folders below it, names of 40 digits, and a few lists.</summary>
    private static void Fill(string backup)
    {
        string device = Path.Combine(backup, "00008030-001A2B3C4D5E6F70");
        var random = new Random(7);
        for (int i = 0; i < Files; i++)
        {
            string name = Convert.ToHexStringLower(SHA1.HashData(BitConverter.GetBytes(i))), folder = Path.Combine(device, name[..2]);
            Directory.CreateDirectory(folder);
            var data = new byte[i % 50 == 0 ? 0 : i % 97 == 0 ? 9_000_001 : random.Next(1, 60_000)];
            random.NextBytes(data);
            File.WriteAllBytes(Path.Combine(folder, name), data);
        }
        File.WriteAllText(Path.Combine(device, "Info.plist"), "<plist/>");
        File.WriteAllText(Path.Combine(device, "Имя телефона – 電話.txt"), "x");
        File.SetAttributes(Path.Combine(device, "Info.plist"), FileAttributes.ReadOnly | FileAttributes.Hidden);
        File.SetLastWriteTimeUtc(Path.Combine(device, "Info.plist"), new DateTime(2024, 5, 6, 7, 8, 9, DateTimeKind.Utc));
        Directory.CreateDirectory(Path.Combine(device, "Snapshot"));
    }

    /// <summary>Every name with its content, time and marks, in one text that can be compared.</summary>
    private static string[] Look(string folder) => new DirectoryInfo(folder).EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 })
        .Select(i => Path.GetRelativePath(folder, i.FullName) + (i is FileInfo f ? $" {f.Length} {f.LastWriteTimeUtc.Ticks} {f.Attributes & (FileAttributes.ReadOnly | FileAttributes.Hidden)} {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f.FullName)))}" : " folder"))
        .Order(StringComparer.Ordinal).ToArray();

    private static string Key(Action move) => Assert.Throws<MoveException>(move).Key;

    /// <summary>For a file that is held until the end of the test. How long Volt waits for one that is soon let go is tested in DiskUsageTests.</summary>
    private static string KeyWhileHeld(Action move)
    {
        FolderMover.Patience = 0.3;
        try { return Key(move); }
        finally { FolderMover.Patience = null; }
    }

    [Fact]
    public void A_backup_moves_away_and_back_without_losing_a_byte() => AwayAndBack(0, output);

    internal static void AwayAndBack(int place, Xunit.Abstractions.ITestOutputHelper output)
    {
        if (OtherDrive() is not { } drive) return;
        string source = SpaceAdvisor.PhoneBackups()[place], target = Path.Combine(drive, "volt-phone-" + place, "iPhone-Backup");
        Assert.False(Directory.Exists(source), "test setup: there is a real backup");
        try
        {
            Fill(source);
            var before = Look(source);
            string open = Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories).First(f => new FileInfo(f).Length > 100);
            void Untouched()
            {
                Assert.False(FolderMover.IsLink(source));
                Assert.Equal(before, Look(source));
                Assert.False(Directory.Exists(target));
                Assert.False(FolderMover.Unfinished(source, target));
            }

            Assert.Equal("", FolderMover.Obstacle(source));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);

            // iTunes is open: it holds a file, whether it lets others read and delete it or not.
            foreach (var share in new[] { FileShare.None, FileShare.Read, FileShare.ReadWrite | FileShare.Delete })
            {
                using (new FileStream(open, FileMode.Open, FileAccess.Read, share)) Assert.Equal("busy", KeyWhileHeld(() => FolderMover.Move(source, target, default)));
                Untouched();
            }

            // It is opened while the copy is being made, and keeps a file open or saves into one.
            FileStream? late = null;
            FolderMover.BeforeSwap = () => { late = new FileStream(open, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); FolderMover.Patience = 0.3; };
            string key = Key(() => FolderMover.Move(source, target, default));
            FolderMover.Patience = null;
            late!.Dispose();
            Assert.Equal("busy", key);
            Untouched();
            string fresh = Path.Combine(source, "00008030-001A2B3C4D5E6F70", "Manifest.db");
            FolderMover.BeforeSwap = () => File.WriteAllText(fresh, "saved in the last moment");
            Assert.Equal("changed", Key(() => FolderMover.Move(source, target, default)));
            FolderMover.BeforeSwap = null;
            Assert.Equal("saved in the last moment", File.ReadAllText(fresh));
            File.Delete(fresh);
            Untouched();

            // Nobody is in the way.
            var moved = FolderMover.Move(source, target, default);
            Assert.Null(moved.Leftover);
            Assert.True(FolderMover.IsLink(source));
            Assert.Equal(target, new DirectoryInfo(source).LinkTarget!.TrimEnd('\\'), ignoreCase: true);
            Assert.Equal(before, Look(target));
            Assert.Equal(before, Look(source)); // through the link
            Assert.False(Directory.Exists(source + FolderMover.OldSuffix));

            // The next backup writes through the old path and lands on the other drive.
            File.WriteAllText(fresh, "the next backup");
            Assert.Equal("the next backup", File.ReadAllText(Path.Combine(target, "00008030-001A2B3C4D5E6F70", "Manifest.db")));
            var with = Look(target);
            Assert.Equal(before.Length + 1, with.Length);

            using (new FileStream(fresh, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) Assert.Equal("busy", KeyWhileHeld(() => FolderMover.Restore(source, target, default)));
            Assert.True(FolderMover.IsLink(source));
            Assert.Equal(with, Look(target));

            var back = FolderMover.Restore(source, target, default);
            Assert.Null(back.Leftover);
            Assert.False(FolderMover.IsLink(source));
            Assert.Equal(with, Look(source));
            Assert.False(Directory.Exists(target));
            Assert.False(FolderMover.Unfinished(source, target));
            output.WriteLine($"PHONE {source} -> {target}: {before.Length} entries, {moved.Bytes} bytes, away and back");
        }
        finally
        {
            FolderMover.BeforeSwap = null;
            FolderMover.Patience = null;
            // Only the two folders made here: whatever else Apple keeps next to them stays.
            foreach (string folder in new[] { source, target })
                if (FolderMover.IsLink(folder)) Directory.Delete(folder);
                else if (Directory.Exists(folder))
                {
                    foreach (string f in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
                    Directory.Delete(folder, true);
                }
        }
    }
}

/// <summary>The other place Apple uses, in a class of its own so that both run side by side.</summary>
public class PhoneMoveStoreTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    public void A_backup_moves_away_and_back_without_losing_a_byte() => PhoneMoveTests.AwayAndBack(1, output);
}
