using Volt.Windows.Recovery;

namespace Volt.Tests;

public class RestoreProgressTests
{
    [Fact]
    public void Every_file_counts_even_an_empty_one_and_one_that_failed()
    {
        string work = Path.Combine(Path.GetTempPath(), "volt-progress-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            string image = Path.Combine(work, "image.bin");
            File.WriteAllBytes(image, new byte[4096]);
            var data = new byte[3 << 20];
            LostFile F(string name, int size) => new() { Name = name, Size = size, Source = LostSource.FileTable, State = LostState.Whole, Blocks = new MemorySource(data), Extents = [new(0, size)] };
            using var recovery = new FileRecovery(image) { Create = path => path.EndsWith("bad.bin", StringComparison.Ordinal) ? throw new IOException("no") : new FileStream(path, FileMode.CreateNew, FileAccess.Write) };
            var told = new List<(double Done, string Name)>();
            var r = recovery.Restore([F("a.txt", 100), F("empty.txt", 0), F("bad.bin", 3 << 20), F("b.bin", 3 << 20)], Path.Combine(work, "to"), true, (d, n) => told.Add((d, n)), default);
            Assert.Equal((3, 1), (r.Written, r.Failed));
            Assert.Equal(told.Select(t => t.Done).Order(), told.Select(t => t.Done)); // never back
            Assert.Equal(1, told[^1].Done, 9);
            Assert.Equal(["a.txt", "empty.txt", "bad.bin", "b.bin"], told.Select(t => t.Name).Distinct());
            Assert.InRange(told.Last(t => t.Name == "bad.bin").Done, 0.5, 0.55);
        }
        finally { Directory.Delete(work, true); }
    }
}
