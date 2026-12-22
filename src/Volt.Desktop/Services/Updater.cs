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
    private const long NeededBytes = 400L << 20;
    private static readonly TimeSpan Stall = TimeSpan.FromSeconds(30);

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
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new UpdateException("network", "timeout"); }
        catch (HttpRequestException ex) { throw new UpdateException("network", ex.Message); }
        catch (IOException ex) { throw new UpdateException("network", ex.Message); }

        report(UpdateStep.Verify, 0);
        string actual = await Task.Run(() => UpdateFiles.Checksum(zip), token);
        // GitHub computes a second checksum itself when a file is uploaded.
        string? github = package.Digest?.StartsWith("sha256:", StringComparison.Ordinal) == true ? package.Digest[7..] : null;
        if (expected is null || actual != expected || github is not null && actual != github) { File.Delete(zip); throw new UpdateException("checksum"); }
        string exe;
        try { exe = await Task.Run(() => UpdateFiles.Unpack(app, zip, version, versionOf), token); }
        catch (InvalidDataException ex) { throw new UpdateException("package", ex.Message); }

        report(UpdateStep.Trial, 0);
        if (trial && !await TryOutAsync(exe, token)) throw new UpdateException("trial");

        token.ThrowIfCancellationRequested(); // the last moment to stop
        report(UpdateStep.Ready, 0);
    }

    private async Task DownloadAsync(string url, string file, long size, Action<double> report, CancellationToken token)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(Stall);
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, limit.Token);
        response.EnsureSuccessStatusCode();
        await using var from = await response.Content.ReadAsStreamAsync(limit.Token);
        await using var to = File.Create(file);
        var buffer = new byte[128 << 10];
        long done = 0;
        for (int n; (n = await from.ReadAsync(buffer, limit.Token)) > 0;)
        {
            await to.WriteAsync(buffer.AsMemory(0, n), limit.Token);
            done += n;
            if (size > 0 && done > size) throw new UpdateException("checksum");
            limit.CancelAfter(Stall); // slow is fine, silence is not
            if (size > 0) report(100.0 * done / size);
        }
        if (size > 0 && done != size) throw new UpdateException("network", $"{done} / {size}");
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
