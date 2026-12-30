using System.Diagnostics;
using System.IO;
using System.Net.Http;

namespace Volt.Desktop.Services;

public enum UpdateStep { Download, Verify, Trial, Ready }

/// <summary>An error with a text key; Detail goes into the text.</summary>
public sealed class UpdateException(string key, string detail = "") : Exception(key + " " + detail)
{
    public string Key { get; } = key;
    public string Detail { get; } = detail;
}

/// <summary>
/// Downloads a release, checks it and tries it out; a guard then puts it in place of the present version. The checksum comes from the same
/// release page as the package: it protects against damaged downloads, while the encrypted connection to GitHub is what
/// tells that both are genuine.
/// </summary>
public sealed class Updater(string app, HttpClient http, string trustedPrefix)
{
    public const string SelfCheckArgument = "--self-check=", WatchArgument = "--update-watch=", FailedArgument = "--update-failed";
    // Package 70 MB, unpacked 165, the guard's copy of Volt.exe 163, and some room to breathe.
    private const long NeededBytes = 600L << 20;
    private static readonly TimeSpan Stall = TimeSpan.FromSeconds(30);
    /// <summary>So many times in a row nothing may arrive before Volt gives up; then the pause doubles as a chance to reconnect.</summary>
    private const int Attempts = 4;
    internal TimeSpan RetryPause { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>"The disk is full" in its two forms.</summary>
    internal static bool Full(IOException ex) => (ex.HResult & 0xFFFF) is 0x70 or 0x27;

    public static string AppFolder => Path.GetDirectoryName(Environment.ProcessPath)!;

    public static Updater ForGitHub()
    {
        var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Volt-update");
        return new(AppFolder, client, $"https://github.com/{OnlineService.Repository}/releases/download/");
    }

    /// <summary>
    /// Everything up to the replacement, which has to wait until Volt has ended: a single-file program loads parts of
    /// itself from its own file while it runs and would crash if that file had been moved.
    /// </summary>
    public async Task PrepareAsync(OnlineService.ReleaseInfo release, Action<UpdateStep, double> report, CancellationToken token, Func<string, string?>? versionOf = null, bool trial = true)
    {
        string version = release.Tag.TrimStart('v'), name = $"Volt-{version}-win-x64.zip";
        var package = release.Assets?.FirstOrDefault(a => a.Name == name) ?? throw new UpdateException("noPackage");
        var sum = release.Assets!.FirstOrDefault(a => a.Name == name + ".sha256") ?? throw new UpdateException("noPackage");
        foreach (var a in new[] { package, sum }) if (!a.Url.StartsWith(trustedPrefix, StringComparison.Ordinal)) throw new UpdateException("noPackage");

        if (WingetCopy.Is(app)) throw new UpdateException("winget", WingetCopy.Command);
        try { UpdateFiles.Begin(app); }
        catch (UnauthorizedAccessException) { throw new UpdateException("access"); }
        catch (IOException ex) { throw new UpdateException("busy", ex.Message); }
        if (new DriveInfo(Path.GetPathRoot(Path.GetFullPath(app))!).AvailableFreeSpace < NeededBytes) throw new UpdateException("space");

        string zip = Path.Combine(UpdateFiles.Work(app), name);
        report(UpdateStep.Download, 0);
        string? expected;
        try
        {
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                limit.CancelAfter(Stall);
                expected = UpdateFiles.ParseChecksum(await http.GetStringAsync(sum.Url, limit.Token));
            }
            await DownloadAsync(package.Url, zip, package.Size, p => report(UpdateStep.Download, p), token);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new UpdateException("network", Volt.Desktop.Infrastructure.ErrorText.Of(new TimeoutException())); }
        catch (HttpRequestException ex) { throw new UpdateException("network", Volt.Desktop.Infrastructure.ErrorText.Of(ex)); }
        catch (IOException ex) when (Full(ex)) { throw new UpdateException("space"); }
        catch (IOException ex) { throw new UpdateException("network", ex.Message); }

        report(UpdateStep.Verify, 0);
        string actual = await Task.Run(() => UpdateFiles.Checksum(zip), token);
        // GitHub computes a second checksum itself when a file is uploaded.
        string? github = package.Digest?.StartsWith("sha256:", StringComparison.Ordinal) == true ? package.Digest[7..] : null;
        if (expected is null || actual != expected || github is not null && actual != github) { File.Delete(zip); throw new UpdateException("checksum"); }
        string exe;
        try { exe = await Task.Run(() => UpdateFiles.Unpack(app, zip, version, versionOf), token); }
        catch (InvalidDataException ex) { throw new UpdateException("package", ex.Message); }
        catch (IOException ex) when (Full(ex)) { throw new UpdateException("space"); }

        report(UpdateStep.Trial, 0);
        if (trial && !await TryOutAsync(exe, token)) throw new UpdateException("trial");

        token.ThrowIfCancellationRequested(); // the last moment to stop
        report(UpdateStep.Ready, 0);
    }

    /// <summary>Downloads the file and goes on where it stopped when the connection breaks.</summary>
    private async Task DownloadAsync(string url, string file, long size, Action<double> report, CancellationToken token)
    {
        await using var to = File.Create(file);
        for (int failures = 0; ;)
        {
            long before = to.Position;
            string problem;
            try
            {
                await ReceiveAsync(url, to, size, report, token);
                if (size <= 0 || to.Position == size) return;
                problem = $"{to.Position} / {size}";
            }
            catch (HttpRequestException ex) when (ex.StatusCode is null or >= System.Net.HttpStatusCode.InternalServerError) { problem = Volt.Desktop.Infrastructure.ErrorText.Of(ex); }
            catch (HttpIOException ex) { problem = Volt.Desktop.Infrastructure.ErrorText.Of(ex); }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { problem = Volt.Desktop.Infrastructure.ErrorText.Of(new TimeoutException()); }
            failures = to.Position > before ? 1 : failures + 1;
            if (failures >= Attempts) throw new UpdateException("network", problem);
            await Task.Delay(RetryPause * failures, token);
        }
    }

    private async Task ReceiveAsync(string url, FileStream to, long size, Action<double> report, CancellationToken token)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(Stall);
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (to.Position > 0) request.Headers.Range = new(to.Position, null);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
        response.EnsureSuccessStatusCode();
        // A server that does not know how to continue sends everything again.
        if (to.Position > 0 && response.StatusCode != System.Net.HttpStatusCode.PartialContent) { to.Position = 0; to.SetLength(0); }
        if (size <= 0 && response.Content.Headers.ContentLength is > 0 and var rest) size = to.Position + rest; // not known beforehand; without it only the progress is missing
        await using var from = await response.Content.ReadAsStreamAsync(limit.Token);
        var buffer = new byte[128 << 10];
        for (int n; (n = await from.ReadAsync(buffer, limit.Token)) > 0;)
        {
            await to.WriteAsync(buffer.AsMemory(0, n), limit.Token);
            if (size > 0 && to.Position > size) throw new UpdateException("checksum");
            limit.CancelAfter(Stall); // slow is fine, silence is not
            if (size > 0) report(100.0 * to.Position / size);
        }
    }

    /// <summary>The new version proves that it starts on this PC, in a process of its own and without touching any data.</summary>
    private static async Task<bool> TryOutAsync(string exe, CancellationToken token)
    {
        string answer = Path.Combine(Path.GetTempPath(), $"volt-check-{Guid.NewGuid():N}.txt");
        var info = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
        info.ArgumentList.Add(SelfCheckArgument + answer);
        try
        {
            using var p = Process.Start(info)!;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
            limit.CancelAfter(TimeSpan.FromSeconds(90));
            try { await p.WaitForExitAsync(limit.Token); }
            catch (OperationCanceledException) { try { p.Kill(); } catch (Exception) { } token.ThrowIfCancellationRequested(); return false; }
            return p.ExitCode == 0 && File.Exists(answer) && File.ReadAllText(answer) == "ok";
        }
        catch (System.ComponentModel.Win32Exception) { return false; } // blocked by policy or a virus scanner
        finally { try { File.Delete(answer); } catch (IOException) { } }
    }

    /// <summary>"--self-check": the parts that fail first on an unusual PC — runtime, texts, native database library.</summary>
    public static int SelfCheck(string answer)
    {
        string folder = Path.Combine(Path.GetTempPath(), $"volt-check-{Guid.NewGuid():N}");
        try
        {
            _ = Volt.Core.Localization.Localizer.DetectLanguage();
            _ = Infrastructure.Loc.T("nav.overview");
            using (Volt.Storage.VoltDatabase.Open(folder)) { }
            File.WriteAllText(answer, "ok");
            return 0;
        }
        catch (Exception) { return 1; }
        finally { try { Directory.Delete(folder, true); } catch (Exception) { } }
    }

    /// <summary>
    /// Starts a copy of the present version that waits for this process to end, replaces the files (or puts the previous
    /// ones back) and watches over the first start. The copy itself is never moved.
    /// </summary>
    public static void StartGuard(string app, bool revert)
    {
        string guard = Path.Combine(UpdateFiles.Work(app), "guard", UpdateFiles.Executable);
        Directory.CreateDirectory(Path.GetDirectoryName(guard)!);
        File.Copy(Environment.ProcessPath!, guard, overwrite: true);
        var info = new ProcessStartInfo(guard) { UseShellExecute = false, WorkingDirectory = app };
        info.ArgumentList.Add($"{WatchArgument}{Environment.ProcessId}|{(revert ? "revert" : "install")}|{app}");
        Process.Start(info)?.Dispose();
    }

    /// <summary>
    /// "--update-watch=pid|install or revert|folder", run by the guard. When the new version ends without ever having shown
    /// its window, the previous one comes back.
    /// </summary>
    public static void Watch(string argument)
    {
        var p = argument.Split('|', 3);
        string app = p[2], exe = Path.Combine(app, UpdateFiles.Executable);
        // Volt that does not end keeps its files; nothing has been changed yet.
        try { using var old = Process.GetProcessById(int.Parse(p[0], System.Globalization.CultureInfo.InvariantCulture)); if (!old.WaitForExit(60_000)) return; } catch (ArgumentException) { /* already gone */ }

        void Start(string? extra = null)
        {
            var info = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = app };
            if (extra is not null) info.ArgumentList.Add(extra);
            Process.Start(info)?.Dispose();
        }
        if (p[1] == "revert") { try { UpdateFiles.RollBack(app); } catch (IOException) { /* stays as it is */ } Start(); return; }
        // Swap puts everything back itself when a file cannot be replaced.
        try { UpdateFiles.Swap(app); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Start(FailedArgument); return; }
        if (FirstStartWorks(app, exe) || !UpdateFiles.RollBack(app)) return;
        Start(FailedArgument);
    }

    private static bool FirstStartWorks(string app, string exe)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = app })!;
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed < TimeSpan.FromMinutes(2) && !UpdateFiles.IsConfirmed(app))
            {
                // Exit code 0 is normal: Volt hands over to its copy with administrator rights.
                if (p.HasExited && p.ExitCode != 0) return UpdateFiles.IsConfirmed(app);
                Thread.Sleep(300);
            }
            return true; // slow is not broken
        }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }
}
