using Volt.Windows.Recovery;

/// <summary>"volt-cli recover &lt;drive or mounted folder&gt; [target folder] [content] [noshadow]": lists lost files and saves them elsewhere.</summary>
internal static class RecoverCli
{
    /// <summary>Prints when each step begins, to see where the time goes.</summary>
    private sealed class Steps(System.Diagnostics.Stopwatch clock) : IProgress<RecoveryProgress>
    {
        private string _last = "";
        public void Report(RecoveryProgress p)
        {
            lock (this) { if (p.Step == _last) return; _last = p.Step; Console.WriteLine($"  {clock.ElapsedMilliseconds,7} ms {p.Step}, memory {Environment.WorkingSet >> 20} MB"); }
        }
    }

    public static int Run(string[] args)
    {
        if (args.Length == 0) { Console.Error.WriteLine("volt-cli recover <drive> [target folder] [content] [noshadow]"); return 2; }
        if (args[0] == "copy" && args.Length >= 3)
        {
            try
            {
                using var limit = args.Length > 3 ? new CancellationTokenSource(TimeSpan.FromSeconds(double.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture))) : new CancellationTokenSource();
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var copy = DriveImage.Copy(args[1], args[2], null, limit.Token);
                Console.WriteLine($"copied {copy.Done:P2} of the drive to {copy.Path} in {watch.Elapsed.TotalSeconds:0.0} s, not readable {copy.Missing} bytes, ended early: {copy.Stopped ?? "no"}");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
        }
        if (args[0] == "partitions")
        {
            for (int disk = 0; disk < 32; disk++) foreach (var p in LostPartitions.Find(disk)) Console.WriteLine($"{p.Address} {(p.FileSystem.Length > 0 ? p.FileSystem : "unknown")} {p.Length >> 20} MB");
            return 0;
        }
        var flags = args.Where(a => a is "content" or "noshadow" or "all" or "stats" or "hurry" || a.StartsWith("find=", StringComparison.Ordinal) || a.StartsWith("finish=", StringComparison.Ordinal)).ToHashSet();
        var paths = args.Where(a => !flags.Contains(a)).ToArray();
        try
        {
            if (LostPartition.Parse(paths[0]) is null && !File.Exists(paths[0]) && !Directory.Exists(paths[0]) && FileRecovery.Unopened(paths[0]) is { } state) Console.WriteLine($"Windows cannot open this drive: {state}");
            using var recovery = new FileRecovery(paths[0]);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            // "finish=20": after so many seconds the thorough search ends and shows what it has.
            using var finish = flags.FirstOrDefault(a => a.StartsWith("finish=", StringComparison.Ordinal)) is { } limit ? new CancellationTokenSource(TimeSpan.FromSeconds(double.Parse(limit[7..], System.Globalization.CultureInfo.InvariantCulture))) : new CancellationTokenSource();
            var r = recovery.Scan(new() { ByContent = flags.Contains("content"), ShadowCopies = !flags.Contains("noshadow"), SystemFiles = flags.Contains("all"), FilmPatience = flags.Contains("hurry") ? TimeSpan.FromMilliseconds(300) : null }, new Steps(clock), default, finish.Token);
            Console.WriteLine($"searched {r.Share:P1} of the drive");
            Console.WriteLine($"found {r.Files.Count} in {clock.ElapsedMilliseconds} ms; trim {r.Trim}, rotating {r.Rotating}, shadow copies {r.ShadowCopies}, unreadable {r.BadBytes}, damaged records {r.BrokenRecords}, table damaged {r.TableDamaged}, folders lost {r.BrokenFolders}, system files left out {r.Hidden}, films left {r.FilmsLeft}, memory {Environment.WorkingSet >> 20} MB");
            if (flags.Contains("stats")) { long seen = GC.GetTotalMemory(false) >> 20, needed = GC.GetTotalMemory(true) >> 20; GC.Collect(2, GCCollectionMode.Aggressive, true, true); Console.WriteLine($"managed {seen} MB, needed {needed} MB, whole program after cleaning {Environment.WorkingSet >> 20} MB"); }
            foreach (var g in r.Files.GroupBy(f => (f.Source, f.State)).OrderBy(g => g.Key)) Console.WriteLine($"  {g.Key.Source} {g.Key.State}: {g.Count()}");
            // Without names or places: how much of the list is worth looking at?
            if (flags.Contains("stats"))
                foreach (var g in r.Files.Where(f => f.Source == LostSource.FileTable).GroupBy(f => f.Kind).OrderByDescending(g => g.Count()))
                {
                    string By(Func<LostFile, string> of) => string.Join(", ", g.GroupBy(of).OrderByDescending(x => x.Count()).Take(9).Select(x => $"{x.Key} {x.Count()}"));
                    Console.WriteLine($"  KIND {g.Key} {g.Count()}: {By(f => f.State.ToString())}; zeros {g.Count(f => f.Zeros)}; folder unknown {g.Count(f => f.FolderUnknown)}; under 4 KB {g.Count(f => f.Size < 4096)}; types {By(f => f.Extension.Length is > 0 and < 7 ? f.Extension : "(other)")}");
                }
            if (flags.Contains("stats"))
                foreach (var g in r.Files.GroupBy(f => f.Kind + " | " + (f.FolderUnknown ? "(unknown)" : string.Join('\\', f.Folder.Split('\\').Take(4)))).OrderByDescending(g => g.Count()).Take(25)) Console.WriteLine($"  {g.Count(),8} {g.Key}");
            // Only numbers, no names: enough to judge how much of the finds by content is clutter.
            if (flags.Contains("stats"))
                foreach (var g in r.Files.Where(f => f.Source == LostSource.Content).GroupBy(f => f.Extension).OrderByDescending(g => g.Count()))
                {
                    var sizes = g.Select(f => f.Size).Order().ToArray();
                    Console.WriteLine($"  content {g.Key,-6} {sizes.Length,7}: under 10 KB {sizes.Count(s => s < 10_000),6}, under 100 KB {sizes.Count(s => s < 100_000),6}, middle {sizes[sizes.Length / 2] >> 10} KB, largest {sizes[^1] >> 20} MB, whole {g.Count(f => f.State == LostState.Whole)}, likely {g.Count(f => f.State == LostState.Likely)}, damaged {g.Count(f => f.State == LostState.Damaged)}");
                }
            if (args.FirstOrDefault(a => a.StartsWith("find=", StringComparison.Ordinal))?[5..] is { } text)
                foreach (var g in r.Files.Where(f => f.Name.Contains(text, StringComparison.OrdinalIgnoreCase)).GroupBy(f => (f.State, f.Zeros))) Console.WriteLine($"  \"{text}\" {g.Key.State}{(g.Key.Zeros ? " (only zeros)" : "")}: {g.Count()}");
            if (paths.Length < 2) return 0;
            // One line per file, so that a test can compare the promise with the result.
            Directory.CreateDirectory(paths[1]);
            File.WriteAllLines(Path.Combine(paths[1], "_list.txt"), r.Files.Select(f => string.Join('|', f.Source, f.State, f.Intact.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture), f.Size, f.Folder, f.Name)));
            File.WriteAllLines(Path.Combine(paths[1], "_places.txt"), r.Files.Select(f => string.Join('|', f.Position, f.State, f.Size, f.Folder, f.Name)));
            var s = recovery.Restore(r.Files.Where(f => f.State != LostState.Lost).ToList(), Path.Combine(paths[1], "files"), keepFolders: true, null, default);
            Console.WriteLine($"saved {s.Written}: complete {s.Complete}, broken {s.Broken}, failed {s.Failed}{(s.Stopped is { } why ? ", ended early: " + why : "")} {string.Join("; ", s.Errors.Take(3))}");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
    }
}
