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
        await new Updater(App, http, Prefix).PrepareAsync(release, report ?? ((_, _) => { }), token, _ => found + "+abc", trial: false);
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
}
