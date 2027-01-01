using System.IO;
using System.Security.Cryptography;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.ViewModels;
using Volt.Windows.Recovery;
using Xunit.Abstractions;

namespace Volt.Tests;

/// <summary>The whole way through the page on a virtual drive, on servers only: somebody cancels, cancels again, saves, and the drive is pulled out.</summary>
[Collection("virtual drives"), Trait("Runs", "drives")]
public class RecoveryPageTests(ITestOutputHelper output)
{
    [Fact]
    public async Task What_was_found_survives_a_cancelled_search_and_a_drive_that_is_pulled_out()
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
        string file = Path.Combine(Path.GetTempPath(), $"volt-page-{Guid.NewGuid():N}.vhd"), script = file + ".txt", select = $"select vdisk file=\"{file}\"", to = file + "-saved";
        // The older kind of image: with the newer one Windows erases deleted files at once, and nothing would be left to find.
        string letter = "NOPQRS".First(c => !Directory.Exists($"{c}:\\")) + ":";
        void Part(params string[] lines)
        {
            File.WriteAllLines(script, lines);
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("diskpart.exe", $"/s \"{script}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
            string said = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            Assert.True(p.ExitCode == 0, said);
        }
        string Hash() { using var s = File.OpenRead(file); return Convert.ToHexString(SHA256.HashData(s)); }
        try
        {
            Part($"create vdisk file=\"{file}\" maximum=200000 type=expandable", select, "attach vdisk", "create partition primary", "format fs=ntfs quick", "assign letter=" + letter[..1]);
            await Task.Delay(1500);
            var random = new Random(3);
            var kept = new Dictionary<string, string>();
            Directory.CreateDirectory(letter + @"\Photos");
            for (int i = 0; i < 12; i++)
            {
                var data = new byte[300_000 + i];
                random.NextBytes(data);
                string path = $@"{letter}\Photos\note{i}.bin";
                // Onto the drive at once: what is deleted before Windows has written it was never there.
                using (var write = File.Create(path)) { write.Write(data); write.Flush(flushToDisk: true); }
                kept[Path.GetFileName(path)] = Convert.ToHexString(SHA256.HashData(data));
            }
            await Task.Delay(1000);
            foreach (string f in Directory.GetFiles(letter + @"\Photos")) File.Delete(f);
            await Task.Delay(1000);
            // What is still in memory is written first: a write-protected drive cannot catch up on it.
            using (var flush = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("powershell.exe", "-NoProfile -Command Write-VolumeCache " + letter[..1]) { UseShellExecute = false, CreateNoWindow = true })!) flush.WaitForExit();
            // From here on nobody can write to it, neither Volt nor Windows.
            Part(select, "detach vdisk");
            string before = Hash();
            Part(select, "attach vdisk readonly");
            for (int i = 0; i < 100 && !Directory.Exists(letter + "\\"); i++) await Task.Delay(100);

            var page = new RecoveryViewModel(null!);
            string root = letter + "\\";
            await page.ScanAsync(root);
            Assert.True(page.HasResult, page.Status);
            page.FilterText = "note";
            for (int i = 0; i < 200 && page.Rows.Count < 12; i++) await Task.Delay(25);
            output.WriteLine($"TRIAL found: {page.Summary} {page.Limit} none {page.NoneFound}, there {(Directory.Exists(root + "Photos") ? Directory.GetFiles(root + "Photos").Length : -1)}");
            Assert.Equal(12, page.Rows.Count);
            page.Select(page.Rows.Take(5).Select(r => r.File!).ToList(), true);
            string chosen = page.SaveText;

            // Cancelled, and once more because it takes a moment.
            var search = page.ScanAsync(root, thorough: true);
            for (int i = 0; i < 400 && !page.CanFinish; i++) await Task.Delay(10);
            output.WriteLine($"TRIAL reading the drive: {page.CanFinish}, {page.Percent:0.0} %");
            page.StopCommand.Execute(null);
            page.StopCommand.Execute(null);
            await search.WaitAsync(TimeSpan.FromSeconds(60));
            page.StopCommand.Execute(null);
            Assert.True(page is { HasResult: true, Running: false, CanDeepen: true });
            Assert.Equal(chosen, page.SaveText);
            await page.SaveAsync(to);
            output.WriteLine("TRIAL after cancelling: " + page.Outcome);
            var saved = Directory.GetFiles(to, "*.bin", SearchOption.AllDirectories);
            Assert.Equal(5, saved.Length);
            Assert.All(saved, f => Assert.Equal(kept[Path.GetFileName(f)], Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)))));
            await page.SaveAsync(root + "x");
            Assert.False(Directory.Exists(root + "x"));

            // Pulled out in the middle of the thorough search.
            page.FilterText = "note";
            for (int i = 0; i < 200 && page.Rows.Count < 12; i++) await Task.Delay(25);
            page.Select(page.Rows.Where(r => r.Selected == false).Take(3).Select(r => r.File!).ToList(), true);
            chosen = page.SaveText;
            await page.SaveAsync(root + "x");
            Assert.Equal(Loc.T("rec.sameDrive"), page.Outcome);
            search = page.ScanAsync(root, thorough: true);
            for (int i = 0; i < 400 && !page.CanFinish; i++) await Task.Delay(10);
            Part(select, "detach vdisk");
            await search.WaitAsync(TimeSpan.FromSeconds(120));
            output.WriteLine("TRIAL pulled out: " + page.Outcome);
            Assert.Equal(Loc.T("rec.gone"), page.Outcome);
            Assert.Equal(chosen, page.SaveText);
            await page.SaveAsync(to);
            output.WriteLine("TRIAL saving without the drive: " + page.Outcome);
            Assert.Equal(chosen, page.SaveText); // still to be saved
            page.Shutdown();
            Assert.Equal(before, Hash());
        }
        finally
        {
            try { Part(select, "detach vdisk"); } catch (Exception ex) { output.WriteLine(ex.Message.Trim()); }
            try { File.Delete(file); File.Delete(script); if (Directory.Exists(to)) Directory.Delete(to, true); } catch (Exception ex) { output.WriteLine(ex.Message); }
        }
    }
}
