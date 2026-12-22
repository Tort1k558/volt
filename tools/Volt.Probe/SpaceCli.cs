using System.Diagnostics;
using Volt.Windows.Inventory;

/// <summary>"volt-cli space C:\ [out.txt] [compare]": size of the largest folders; "compare" checks the fast scanner against the folder walk.</summary>
internal static class SpaceCli
{
    public static int Run(string[] args)
    {
        string root = args.Length > 0 ? args[0] : @"C:\";
        using var output = args.Length > 1 ? new StreamWriter(args[1]) { AutoFlush = true } : null;
        void Print(string line) { Console.WriteLine(line); output?.WriteLine(line); }
        try
        {
            static string Gb(long b) => (b / 1073741824.0).ToString("0.0");
            var clock = Stopwatch.StartNew();
            bool fast = MftScanner.Supports(root);
            var a = fast ? MftScanner.Scan(root, default, null, Print) : DiskUsage.Scan(root, default);
            Print($"{(fast ? "file table" : "folders")}: {clock.Elapsed.TotalSeconds:0.0} s, files {a.Totals.Files}, {Gb(a.Totals.Bytes)} GB, skipped {a.Totals.Skipped}");
            var drive = new DriveInfo(root);
            Print($"in use according to Windows: {Gb(drive.TotalSize - drive.TotalFreeSpace)} GB");
            Print($"wrong sums: {a.Root.Descendants().Append(a.Root).Count(n => n.Folder && n.Bytes != n.Children.Sum(c => c.Bytes) + n.SmallBytes)}");
            foreach (var n in a.Root.Children.Take(12)) Print($"  {Gb(n.Bytes),6} {n.Name}");
            if (args.FirstOrDefault(x => x.StartsWith("save=", StringComparison.Ordinal)) is { } save) { new Volt.Windows.Space.SpaceHistory(save[5..]).Save(a); Print("saved"); }
            if (args.Contains("compare") && fast)
            {
                clock.Restart();
                var b = DiskUsage.Scan(root, default);
                Print($"folders: {clock.Elapsed.TotalSeconds:0.0} s, files {b.Totals.Files}, {Gb(b.Totals.Bytes)} GB, skipped {b.Totals.Skipped}");
                var left = a.Root.Descendants().GroupBy(n => n.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Bytes, StringComparer.OrdinalIgnoreCase);
                var right = b.Root.Descendants().GroupBy(n => n.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Bytes, StringComparer.OrdinalIgnoreCase);
                int same = left.Count(p => right.TryGetValue(p.Key, out long v) && v == p.Value);
                Print($"entries {left.Count} / {right.Count}, identical {same}");
                foreach (var p in left.Keys.Union(right.Keys, StringComparer.OrdinalIgnoreCase).Select(k => (k, l: left.GetValueOrDefault(k), r: right.GetValueOrDefault(k)))
                    .OrderByDescending(x => Math.Abs(x.l - x.r)).Take(14)) Print($"  {Gb(p.l),6} vs {Gb(p.r),6}  {p.k}");
            }
            return 0;
        }
        catch (Exception ex) { Print(ex.ToString()); return 1; }
    }
}