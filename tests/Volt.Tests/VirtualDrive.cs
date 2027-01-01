using System.Diagnostics;

namespace Volt.Tests;

/// <summary>
/// A virtual drive made by Windows, for tests that need a real file system. On the servers of GitHub only. It waits until Windows has really
/// done what was asked for, instead of a fixed time after every step: that is quicker, and still right when the server is slow.
/// </summary>
internal sealed class VirtualDrive : IDisposable
{
    /// <summary>Tests with such drives take minutes and run one after the other, so they have a job of their own (drives.yml).</summary>
    public const string Trait = "Runs", Drives = "drives";

    public static bool Here => Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true";

    private readonly Action<string> _say;
    private readonly string _script;
    public string File { get; }
    /// <summary>"N:"</summary>
    public string Letter { get; }
    public string Root => Letter + "\\";
    public string Select => $"select vdisk file=\"{File}\"";
    public string Volume => "select volume " + Letter[..1];

    public VirtualDrive(string letters, string extension, Action<string> say)
    {
        _say = say;
        File = Path.Combine(Path.GetTempPath(), $"volt-drive-{Guid.NewGuid():N}.{extension}");
        _script = File + ".txt";
        Letter = letters.First(c => !Directory.Exists($"{c}:\\")) + ":";
    }

    /// <summary>Creates it with one partition. Without a file system when <paramref name="system"/> is null.</summary>
    public void Create(int megabytes, string type, string? system)
    {
        List<string> lines = [$"create vdisk file=\"{File}\" maximum={megabytes} type={type}", Select, "attach vdisk", "create partition primary"];
        if (system is not null) lines.Add($"format fs={system} quick");
        Part([.. lines, "assign letter=" + Letter[..1]]);
        if (system is not null) Until(Ready, "the new drive does not answer");
    }

    public void Format(string system, string cluster)
    {
        Run("cmd.exe", $"/c format {Letter} /FS:{system} /A:{cluster} /Q /Y /V:VOLT");
        Until(Ready, "the formatted drive does not answer");
    }

    public void Attach() { Part(Select, "attach vdisk"); Until(Ready, "the drive has not come back"); }
    public void Detach() { Part(Select, "detach vdisk"); Until(() => !Directory.Exists(Root), "the drive is still there"); }

    /// <summary>Whether its file system answers; the letter alone comes earlier.</summary>
    private bool Ready()
    {
        try { var d = new DriveInfo(Letter); return d.IsReady && d.TotalFreeSpace > 0 && Directory.Exists(Root); }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    public void Part(params string[] lines)
    {
        System.IO.File.WriteAllLines(_script, lines);
        Run("diskpart.exe", $"/s \"{_script}\"");
    }

    private static void Run(string exe, string arguments)
    {
        using var p = Process.Start(new ProcessStartInfo(exe, arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
        string said = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, said);
    }

    public static void Until(Func<bool> done, string what, double seconds = 60)
    {
        var clock = Stopwatch.StartNew();
        while (!done())
        {
            Assert.True(clock.Elapsed.TotalSeconds < seconds, what);
            Thread.Sleep(50);
        }
    }

    public void Dispose()
    {
        // What went wrong before says more than this.
        try { Part(Select, "detach vdisk"); } catch (Exception ex) { _say(ex.Message); }
        try { System.IO.File.Delete(File); System.IO.File.Delete(_script); } catch (Exception ex) { _say(ex.Message); }
    }
}
