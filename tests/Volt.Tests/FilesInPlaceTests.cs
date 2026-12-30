using System.IO;
using Volt.Desktop.Infrastructure;
using Volt.Windows.Inventory;
using Found = Volt.Windows.Inventory.FilesInPlace.Found;

namespace Volt.Tests;

/// <summary>A drive that may be forged has files on it, and "copy everything elsewhere first" was the only answer.</summary>
[Collection("virtual drives")] // one after the other: they see each other's drives come and go
public class FilesInPlaceTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const long Gb = 1L << 30;
    private static List<FilesInPlace.Seen> Files(int count, Func<int, Found> what) => [.. Enumerable.Range(0, count).Select(i => new FilesInPlace.Seen(i * Gb, what(i)))];

    [Fact]
    public void The_place_where_files_stop_being_intact_gives_a_forgery_away()
    {
        var r = FilesInPlace.Conclude(Files(100, i => i < 30 ? Found.Good : i % 9 == 0 ? Found.Good : i % 2 == 0 ? Found.Blank : Found.Wrong), 1024 * Gb)!;
        Assert.Equal("seen-forged", r.Verdict);
        Assert.InRange(r.Good, 29 * Gb, 32 * Gb);
        Assert.Equal(("seen-ok", 99 * Gb), FilesInPlace.Conclude(Files(100, _ => Found.Good), 1024 * Gb) is var ok ? (ok!.Verdict, ok.Good) : default);
        // A few strange files are on every drive, also when they are the last ones.
        Assert.Equal("seen-ok", FilesInPlace.Conclude(Files(300, i => i % 60 == 0 ? Found.Wrong : Found.Good), 1024 * Gb)!.Verdict);
        Assert.Equal("seen-ok", FilesInPlace.Conclude(Files(300, i => i >= 297 ? Found.Wrong : Found.Good), 1024 * Gb)!.Verdict);
        // The far end written over the front: nothing is parted, but empty files are no accident.
        Assert.Equal("seen-broken", FilesInPlace.Conclude(Files(200, i => i % 8 == 0 ? Found.Blank : Found.Good), 1024 * Gb)!.Verdict);
        Assert.Null(FilesInPlace.Conclude(Files(12, _ => Found.Good), 1024 * Gb));
    }

    [Fact]
    public void A_beginning_is_judged_with_care()
    {
        byte[] png = [0x89, .. "PNG"u8, 13, 10, 26, 10, .. new byte[600]], noise = new byte[4096];
        new Random(1).NextBytes(noise);
        Assert.Equal(Found.Good, FilesInPlace.Judge("png", png));
        Assert.Equal(Found.Blank, FilesInPlace.Judge("png", new byte[4096]));
        Assert.Equal(Found.Blank, FilesInPlace.Judge("jpg", Enumerable.Repeat((byte)0xFF, 4096).ToArray()));
        Assert.Equal(Found.Wrong, FilesInPlace.Judge("png", noise));
        Assert.Null(FilesInPlace.Judge("ts", System.Text.Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("export const a = 1;\n", 60)))));
        foreach (string v in new[] { "seen-ok", "seen-forged", "seen-broken" }) foreach (string part in new[] { "", ".text" }) Assert.NotEqual($"ds.size.{v}{part}", Loc.F($"ds.size.{v}{part}", "1", "2", "3"));
    }

    /// <summary>A virtual drive whose far part is wiped behind the back of Windows, as a forged one does it. On GitHub only.</summary>
    [Theory]
    [InlineData("exfat")]
    [InlineData("fat32")]
    [InlineData("ntfs")]
    public void A_forged_drive_with_files_is_recognised(string system)
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
        string file = Path.Combine(Path.GetTempPath(), $"volt-fake-{Guid.NewGuid():N}.vhd"), letter = "HIJKLM".First(c => !Directory.Exists($"{c}:\\")) + ":", script = file + ".txt", select = $"select vdisk file=\"{file}\"";
        void Part(params string[] lines)
        {
            File.WriteAllLines(script, lines);
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("diskpart.exe", $"/s \"{script}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
            string said = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            if (p.ExitCode != 0) output.WriteLine(said);
            Thread.Sleep(1500);
        }
        try
        {
            Part($"create vdisk file=\"{file}\" maximum=400 type=fixed", select, "attach vdisk", "create partition primary", $"format fs={system} quick", "assign letter=" + letter[..1]);
            var random = new Random(3);
            for (int i = 0; i < 300; i++)
            {
                var data = new byte[1 << 20];
                random.NextBytes(data);
                ((byte[])[0x89, .. "PNG"u8, 13, 10, 26, 10]).CopyTo(data, 0);
                File.WriteAllBytes($"{letter}\\photo {i}.png", data);
            }
            var before = FilesInPlace.Look(letter + "\\", 400 << 20)!;
            output.WriteLine($"FAKE {system} whole: {before.Verdict}, {before.Marks} files, up to {before.Good >> 20} MB");
            Assert.Equal("seen-ok", before.Verdict);
            Part(select, "detach vdisk");
            // A fixed virtual drive is a plain copy of the drive. The tables of FAT and exFAT lie in front, that of NTFS in the first third.
            using (var raw = new FileStream(file, FileMode.Open, FileAccess.Write)) { raw.Position = 200 << 20; raw.Write(new byte[180 << 20]); }
            Part(select, "attach vdisk");
            var after = FilesInPlace.Look(letter + "\\", 400 << 20)!;
            output.WriteLine($"FAKE {system} forged: {after.Verdict}, {after.Failed} of {after.Marks} behind {after.Good >> 20} MB");
            Assert.Equal("seen-forged", after.Verdict);
            Assert.InRange(after.Good >> 20, 190, 210);
        }
        finally { Part(select, "detach vdisk"); File.Delete(file); File.Delete(script); }
    }
}
