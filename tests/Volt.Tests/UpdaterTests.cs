using System.IO.Compression;
using System.Net;
using Volt.Desktop.Services;

namespace Volt.Tests;

public sealed class UpdaterTests : IDisposable
{
    private readonly TempDir _temp = new();
    private string App => Path.Combine(_temp.Path, "Volt");
    private const string Version = "1.2.0-alpha.1", Prefix = "https://example.test/download/";

    public UpdaterTests()
    {
        Write("Volt.exe", "old program");
        Write(@"Catalog\cpu.jsonl", "old list");
        Write("obsolete.txt", "stays");
        Write("portable.txt", "");
        Write(@"data\volt.db", "recordings");
        Write(@"data\settings.json", "settings");
    }
    public void Dispose() => _temp.Dispose();

    private void Write(string name, string text) { string f = Path.Combine(App, name); Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllText(f, text); }
    private string Read(string name) => File.ReadAllText(Path.Combine(App, name));

    private static byte[] Package(params (string Name, string Text)[] files)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, text) in files) { using var w = new StreamWriter(zip.CreateEntry(name).Open()); w.Write(text); }
        return stream.ToArray();
    }
    private static byte[] Good => Package(("Volt.exe", "new program"), ("Catalog/cpu.jsonl", "new list"), ("Catalog/extra.txt", "added"));

    private sealed class Server(Dictionary<string, byte[]> files) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(files.TryGetValue(request.RequestUri!.Segments[^1], out var body) ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) } : new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private async Task Install(byte[] zip, string? checksum = null, string? digest = null, string found = Version, string prefix = Prefix, long? size = null, CancellationToken token = default, Action<UpdateStep, double>? report = null)
    {
        string before = Read("Volt.exe"), name = $"Volt-{Version}-win-x64.zip";
        string sum = checksum ?? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(zip)).ToLowerInvariant();
        var http = new HttpClient(new Server(new() { [name] = zip, [name + ".sha256"] = System.Text.Encoding.ASCII.GetBytes($"{sum}  {name}\r\n") }));
        var release = new OnlineService.ReleaseInfo("v" + Version, "", true, DateTime.UtcNow, "", [new(name, prefix + name, size ?? zip.Length, digest), new(name + ".sha256", prefix + name + ".sha256", 0, null)]);
        await new Updater(App, http, Prefix) { RetryPause = TimeSpan.Zero }.PrepareAsync(release, report ?? ((_, _) => { }), token, _ => found + "+abc", trial: false);
        AssertProgram(before); // preparing alone must not touch the running program
        UpdateFiles.Swap(App);
    }

    private void AssertProgram(string text) => Assert.Equal(text, Read("Volt.exe"));

    private void AssertUntouched()
    {
        Assert.Equal(("old program", "old list"), (Read("Volt.exe"), Read(@"Catalog\cpu.jsonl")));
        Assert.False(File.Exists(Path.Combine(App, @"Catalog\extra.txt")));
        Assert.Equal("recordings", Read(@"data\volt.db"));
    }

    [Fact]
    public async Task Replaces_the_program_and_nothing_else_and_can_go_back()
    {
        await Install(Good);
        Assert.Equal(("new program", "new list", "added"), (Read("Volt.exe"), Read(@"Catalog\cpu.jsonl"), Read(@"Catalog\extra.txt")));
        Assert.Equal(("recordings", "settings", "stays"), (Read(@"data\volt.db"), Read(@"data\settings.json"), Read("obsolete.txt")));
        Assert.True(File.Exists(Path.Combine(App, "portable.txt")));
        Assert.True(UpdateFiles.Confirm(App));
        Assert.False(UpdateFiles.Confirm(App)); // reported once
        Assert.True(UpdateFiles.RollBack(App));
        AssertUntouched();
        Assert.False(UpdateFiles.CanRollBack(App));
    }

    [Fact]
    public async Task A_second_update_after_the_first_works()
    {
        await Install(Good);
        UpdateFiles.Confirm(App);
        await Install(Package(("Volt.exe", "third program")));
        Assert.Equal("third program", Read("Volt.exe"));
        UpdateFiles.RollBack(App);
        Assert.Equal("new program", Read("Volt.exe"));
    }

    [Fact]
    public async Task Damaged_wrong_or_foreign_packages_are_refused()
    {
        async Task<string> Key(Task t) => (await Assert.ThrowsAsync<UpdateException>(() => t)).Key;
        Assert.Equal("checksum", await Key(Install(Good, checksum: new string('0', 64))));
        Assert.Equal("checksum", await Key(Install(Good, checksum: "not a checksum")));
        Assert.Equal("checksum", await Key(Install(Good, digest: "sha256:" + new string('1', 64))));
        Assert.Equal("checksum", await Key(Install(Good, size: 10)));
        Assert.Equal("network", await Key(Install(Good, size: 10_000_000)));
        Assert.Equal("package", await Key(Install(Good, found: "1.0.0")));
        Assert.Equal("package", await Key(Install(Package(("readme.txt", "no program")))));
        Assert.Equal("package", await Key(Install(Package(("Volt.exe", "x"), ("data/volt.db", "overwrites recordings")))));
        Assert.Equal("package", await Key(Install(Package(("Volt.exe", "x"), ("../outside.txt", "escapes")))));
        Assert.Equal("noPackage", await Key(Install(Good, prefix: "https://evil.test/download/")));
        AssertUntouched();
        Assert.False(File.Exists(Path.Combine(_temp.Path, "outside.txt")));
    }

    [Fact]
    public async Task Cancelling_before_the_replacement_changes_nothing()
    {
        using var source = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Install(Good, token: source.Token, report: (s, _) => { if (s == UpdateStep.Trial) source.Cancel(); }));
        AssertUntouched();
    }

    [Fact]
    public async Task A_file_that_cannot_be_replaced_brings_everything_back()
    {
        using (File.Open(Path.Combine(App, "Volt.exe"), FileMode.Open, FileAccess.Read, FileShare.Read)) // somebody holds the file
            await Assert.ThrowsAnyAsync<IOException>(() => Install(Good));
        AssertUntouched();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task A_power_loss_in_the_middle_is_undone_at_the_next_start(int moved)
    {
        await Install(Good);
        // Reconstruct the moment after some files had been moved: the rest is still in "new" and in place.
        string work = UpdateFiles.Work(App);
        string state = Path.Combine(work, "state.txt");
        var plan = File.ReadAllText(state).Split('\n').Skip(1).ToList();
        foreach (string line in plan.Skip(moved))
        {
            string f = line[1..], fresh = Path.Combine(work, "new", f);
            Directory.CreateDirectory(Path.GetDirectoryName(fresh)!);
            File.Move(Path.Combine(App, f), fresh);
            if (line[0] == '=') File.Move(Path.Combine(work, "old", f), Path.Combine(App, f));
        }
        File.WriteAllText(state, string.Join('\n', plan.Prepend("swapping")));
        UpdateFiles.Recover(App);
        AssertUntouched();
    }

    [Theory]
    [InlineData("AEA0D59D6C204B8E373F1F0C8FE4D4DB5EAC9A7A20AEEF33F6B73CF2418478AF  Volt.zip\r\n", "aea0d59d6c204b8e373f1f0c8fe4d4db5eac9a7a20aeef33f6b73cf2418478af")]
    [InlineData("<html>not found</html>", null)]
    [InlineData("", null)]
    public void Checksums_are_read_strictly(string text, string? expected) => Assert.Equal(expected, UpdateFiles.ParseChecksum(text));

    [Fact]
    public void Release_notes_are_shown_in_the_language_of_the_user()
    {
        const string notes = "## [1.0]\r\n### Added\r\n- **Drive speed**: `new`.\r\n  - detail\r\n\r\n### По-русски\r\n- **Скорость дисков**\r\n";
        Assert.Equal("•  Скорость дисков", Volt.Desktop.ViewModels.UpdateViewModel.ShortNotes(notes, "ru"));
        Assert.Equal("•  Drive speed: new.", Volt.Desktop.ViewModels.UpdateViewModel.ShortNotes(notes, "en"));
        Assert.Equal("•  Only English", Volt.Desktop.ViewModels.UpdateViewModel.ShortNotes("- Only English", "ru"));
    }

    private (string, string, bool) Program() => (Read("Volt.exe"), Read(@"Catalog\cpu.jsonl"), File.Exists(Path.Combine(App, @"Catalog\extra.txt")));
    private static readonly (string, string, bool) OldProgram = ("old program", "old list", false), NewProgram = ("new program", "new list", true);

    /// <summary>Ends the work before step n; false when there are not so many steps.</summary>
    private static bool Cut(int n, Action work)
    {
        int step = 0;
        UpdateFiles.CutHere = () => step++ == n;
        try { work(); return false; }
        catch (UpdateFiles.PowerCut) { return true; }
        finally { UpdateFiles.CutHere = null; }
    }

    [Fact]
    public void Whenever_the_power_goes_there_is_a_program_to_start_and_it_ends_up_whole()
    {
        int cuts = 0;
        for (int n = 0; ; n++)
        {
            using var fresh = new UpdaterTests();
            UpdateFiles.Begin(fresh.App);
            string zip = Path.Combine(UpdateFiles.Work(fresh.App), "p.zip");
            File.WriteAllBytes(zip, Good);
            UpdateFiles.Unpack(fresh.App, zip, Version, _ => Version);
            bool cut = Cut(n, () => UpdateFiles.Swap(fresh.App));
            Assert.Contains(fresh.Read("Volt.exe"), new[] { "old program", "new program" });
            // The power may go again during the repair itself.
            for (int m = 0; m < 2; m++) { Cut(m, () => UpdateFiles.Recover(fresh.App)); Assert.True(File.Exists(Path.Combine(fresh.App, "Volt.exe"))); }
            UpdateFiles.Recover(fresh.App);
            var end = fresh.Program();
            Assert.True(end == OldProgram || end == NewProgram, $"step {n}: {end}");
            Assert.Equal("recordings", fresh.Read(@"data\volt.db"));
            if (!cut) { Assert.Equal(NewProgram, end); break; }
            cuts++;
        }
        Assert.True(cuts >= 6, $"only {cuts} steps");
    }

    [Fact]
    public async Task Going_back_can_be_repeated_after_a_power_loss()
    {
        for (int n = 0; ; n++)
        {
            using var fresh = new UpdaterTests();
            await fresh.Install(Good);
            UpdateFiles.Confirm(fresh.App);
            bool cut = Cut(n, () => UpdateFiles.RollBack(fresh.App));
            Assert.True(File.Exists(Path.Combine(fresh.App, "Volt.exe")));
            UpdateFiles.Recover(fresh.App);
            UpdateFiles.RollBack(fresh.App);
            Assert.Equal(OldProgram, fresh.Program());
            if (!cut) break;
        }
    }

    [Fact]
    public void An_update_cut_off_by_an_earlier_version_is_repaired()
    {
        // Up to 0.48 the old file was moved away before the new one came.
        UpdateFiles.Begin(App);
        string work = UpdateFiles.Work(App);
        Write(@".volt-update\new\Volt.exe", "new program");
        Write(@".volt-update\old\Catalog\cpu.jsonl", "old list");
        Write(@"Catalog\cpu.jsonl", "new list");
        Directory.CreateDirectory(Path.Combine(work, "old"));
        File.Move(Path.Combine(App, "Volt.exe"), Path.Combine(work, "old", "Volt.exe"));
        File.WriteAllText(Path.Combine(work, "state.txt"), "swapping\n=Catalog\\cpu.jsonl\n=Volt.exe");
        UpdateFiles.Recover(App);
        Assert.Equal(OldProgram, Program());
    }

    /// <summary>Breaks the connection after every few bytes, and knows how to continue, or not.</summary>
    private sealed class Shaky(byte[] zip, string checksum, int piece, bool resumes, int silent = 0) : HttpMessageHandler
    {
        public readonly List<long> Starts = [];
        private int _silent = silent;
        private sealed class Breaking(byte[] rest, int limit) : MemoryStream(rest)
        {
            public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
            {
                int left = limit - (int)Position;
                if (left <= 0 && Position < Length) throw new HttpIOException(HttpRequestError.ResponseEnded, "broken");
                return base.ReadAsync(buffer[..Math.Min(buffer.Length, Math.Max(left, 0))], token);
            }
        }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.RequestUri!.AbsolutePath.EndsWith(".sha256", StringComparison.Ordinal)) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(checksum) });
            int from = (int)(request.Headers.Range?.Ranges.First().From ?? 0);
            Starts.Add(from);
            if (Starts.Count > 1 && _silent-- > 0) throw new HttpRequestException("no route");
            int start = resumes ? from : 0;
            return Task.FromResult(new HttpResponseMessage(start > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK) { Content = new StreamContent(new Breaking(zip[start..], piece)) });
        }
    }

    private async Task<Shaky> Download(Shaky server, byte[] zip)
    {
        string name = $"Volt-{Version}-win-x64.zip";
        var release = new OnlineService.ReleaseInfo("v" + Version, "", true, DateTime.UtcNow, "", [new(name, Prefix + name, zip.Length, null), new(name + ".sha256", Prefix + name + ".sha256", 0, null)]);
        await new Updater(App, new HttpClient(server), Prefix) { RetryPause = TimeSpan.Zero }.PrepareAsync(release, (_, _) => { }, default, _ => Version, trial: false);
        return server;
    }
    private static string Sum(byte[] zip) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(zip));

    [Fact]
    public async Task A_broken_download_goes_on_where_it_stopped()
    {
        var zip = Good;
        var server = await Download(new(zip, Sum(zip), piece: 100, resumes: true, silent: 2), zip);
        Assert.True(server.Starts.Count > 4);
        Assert.Equal(server.Starts.Order(), server.Starts); // never from the beginning again
        UpdateFiles.Swap(App);
        Assert.Equal(NewProgram, Program());
    }

    [Fact]
    public async Task A_connection_that_never_gets_through_ends_with_a_clear_error()
    {
        var zip = Good;
        Assert.Equal("network", (await Assert.ThrowsAsync<UpdateException>(() => Download(new(zip, Sum(zip), piece: 0, resumes: true), zip))).Key);
        AssertUntouched();
    }

    [Theory]
    [InlineData(unchecked((int)0x80070070), true)]
    [InlineData(unchecked((int)0x80070027), true)]
    [InlineData(unchecked((int)0x80070020), false)]
    public void A_full_drive_is_called_by_its_name(int code, bool full) => Assert.Equal(full, Updater.Full(new IOException("x", code)));

    /// <summary>winget keeps a checksum of every file: after an update by Volt itself it can neither remove nor update the program.</summary>
    [Theory]
    [InlineData(@"C:\Users\a\AppData\Local\Microsoft\WinGet\Packages\Tort1k558.Volt_Microsoft.Winget.Source_8wekyb3d8bbwe", true)]
    [InlineData(@"C:\Users\a\AppData\Local\Microsoft\WinGet\Packages\Tort1k558.Volt__DefaultSource\", true)]
    [InlineData(@"C:\Program Files\WinGet\Packages\tort1k558.volt__DefaultSource", true)]
    [InlineData(@"D:\Programs\Volt", true)] // "--location", known from the list of installed programs
    [InlineData(@"D:\Programs\Volt 2", false)]
    [InlineData(@"D:\Programs", false)]
    [InlineData(@"C:\Users\a\Downloads\Volt", false)]
    [InlineData(@"C:\Users\a\AppData\Local\Microsoft\WinGet\Packages\Other.Program__DefaultSource\Volt", false)]
    [InlineData(@"D:\WinGet\Volt", false)]
    public void CopiesOfWingetAreRecognised(string folder, bool winget) =>
        Assert.Equal(winget, WingetCopy.Is(folder, ["", @"D:\Programs\Volt\"]));

    /// <summary>Found in a review: a portable copy keeps its data beside the program, and from the second start on no setting was stored.</summary>
    [Fact]
    public void ARunningCopyCanStillWriteItsOwnData()
    {
        Write(@"data\settings.json", "{}");
        string data = Path.Combine(App, "data"), file = Path.Combine(data, "settings.json");
        var held = WingetCopy.Hold(App, data);
        try
        {
            new AppSettings { BackgroundMinutes = 45 }.Save(file);
            Assert.Equal(45, AppSettings.Load(file).BackgroundMinutes);
            Assert.ThrowsAny<IOException>(() => File.Delete(Path.Combine(App, "Volt.exe")));
        }
        finally { held.ForEach(x => x.Dispose()); }
    }

    [Fact]
    public void FilesOfARunningCopyCannotBeRemovedHalfway()
    {
        Write("Tort1k558.Volt__DefaultSource.db", "list of winget");
        var held = WingetCopy.Hold(App);
        try
        {
            Assert.ThrowsAny<IOException>(() => File.Delete(Path.Combine(App, "Volt.exe")));
            Assert.ThrowsAny<IOException>(() => File.Delete(Path.Combine(App, @"Catalog\cpu.jsonl")));
            Assert.Equal("old list", Read(@"Catalog\cpu.jsonl")); // still readable for everybody
            File.Delete(Path.Combine(App, "Tort1k558.Volt__DefaultSource.db"));
        }
        finally { held.ForEach(f => f.Dispose()); }
        File.Delete(Path.Combine(App, "Volt.exe"));
    }

    [Fact]
    public async Task ACopyOfWingetIsNotTouched()
    {
        string app = Path.Combine(_temp.Path, "WinGet", "Packages", "Tort1k558.Volt__DefaultSource");
        Directory.CreateDirectory(app);
        File.WriteAllText(Path.Combine(app, "Volt.exe"), "old program");
        string name = $"Volt-{Version}-win-x64.zip";
        var release = new OnlineService.ReleaseInfo("v" + Version, "", true, DateTime.UtcNow, "", [new(name, Prefix + name, 1, null), new(name + ".sha256", Prefix + name + ".sha256", 0, null)]);
        var ex = await Assert.ThrowsAsync<UpdateException>(() => new Updater(app, new HttpClient(new Server([])), Prefix).PrepareAsync(release, (_, _) => { }, default));
        Assert.Equal("winget", ex.Key);
        Assert.Equal(["Volt.exe"], Directory.EnumerateFileSystemEntries(app).Select(f => Path.GetFileName(f)!));
    }
}
