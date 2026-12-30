using System.Diagnostics;
using System.IO;
using Volt.Windows.Space;

namespace Volt.Tests;

/// <summary>"Find out which process is locking a file or folder in Windows" (superuser.com/questions/117902, 2.1 million views).</summary>
public sealed class FileHoldersTests(Xunit.Abstractions.ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("volt-holders-").FullName;
    private readonly List<Process> _started = [];

    public void Dispose()
    {
        foreach (var p in _started) { try { p.Kill(); p.WaitForExit(5000); } catch (InvalidOperationException) { } p.Dispose(); }
        try { Directory.Delete(_root, recursive: true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* the server is thrown away */ }
    }

    private Process Run(string exe, string args, string? folder = null)
    {
        var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardInput = true, WorkingDirectory = folder ?? "" })!;
        _started.Add(p);
        return p;
    }

    private Process PowerShell(string command)
    {
        var p = Run("powershell.exe", $"-NoProfile -Command \"{command}; 'ready'; Start-Sleep 60\"");
        while (p.StandardOutput.ReadLine() is { } line && line != "ready") { }
        return p;
    }

    private HolderReport Who(string path)
    {
        var r = FileHolders.Who(path, TimeSpan.FromSeconds(20));
        output.WriteLine($"HOLD {Path.GetFileName(path)}: {string.Join(", ", r.Holders.Select(h => $"{h.Name} x{h.Count}"))}; looked {r.Looked}, refused {r.Refused}");
        return r;
    }

    [Fact]
    public void An_open_file_is_found_by_itself_and_through_its_folder()
    {
        string sub = Directory.CreateDirectory(Path.Combine(_root, "photos", "inner")).FullName, file = Path.Combine(sub, "a.txt"), free = Path.Combine(_root, "free.txt");
        File.WriteAllText(file, "x"); File.WriteAllText(free, "x");
        var p = PowerShell($"$f=[IO.File]::Open('{file}','Open','ReadWrite','None')");
        Assert.Equal((p.Id, "powershell.exe"), Assert.Single(Who(file).Holders) is var h ? (h.Pid, h.Name) : default);
        var folder = Assert.Single(Who(_root).Holders);
        Assert.Equal((p.Id, file), (folder.Pid, folder.Example));
        Assert.Empty(Who(free).Holders); // and asking does not name Volt itself
    }

    [Fact]
    public void A_program_that_only_stands_in_a_folder_is_found()
    {
        string sub = Directory.CreateDirectory(Path.Combine(_root, "work")).FullName;
        var p = Run("cmd.exe", "/k", sub);
        for (int i = 0; i < 30 && !Who(_root).Holders.Any(h => h.Pid == p.Id); i++) Thread.Sleep(500);
        Assert.Contains(Who(_root).Holders, h => h.Pid == p.Id);
    }

    /// <summary>The usual case: the program that is to be deleted still runs, or another one has loaded its library.</summary>
    [Fact]
    public void A_running_program_and_a_loaded_library_are_found()
    {
        string exe = Path.Combine(_root, "game.exe"), dll = Path.Combine(_root, "part.dll");
        File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), exe);
        File.Copy(typeof(Assert).Assembly.Location, dll);
        var game = Run(exe, "-n 60 127.0.0.1");
        var loader = PowerShell($"Add-Type -Name L -Namespace N -MemberDefinition '[DllImport(\\\"kernel32.dll\\\", CharSet=CharSet.Unicode)] public static extern IntPtr LoadLibraryExW(string f, IntPtr z, uint k);'; $h=[N.L]::LoadLibraryExW('{dll}',0,0)");
        Assert.Contains(Who(exe).Holders, h => h.Pid == game.Id);
        Assert.Contains(Who(dll).Holders, h => h.Pid == loader.Id);
    }

    /// <summary>Programs that let others delete their files still keep a folder from being renamed.</summary>
    [Fact]
    public void A_holder_that_shares_everything_is_found_as_well()
    {
        string file = Path.Combine(_root, "shared.txt");
        File.WriteAllText(file, "x");
        var p = PowerShell($"$f=[IO.File]::Open('{file}','Open','Read','ReadWrite,Delete')");
        Assert.Equal(p.Id, Assert.Single(Who(_root).Holders).Pid);
    }

    [Fact]
    public void The_answer_says_what_is_known_and_what_is_not()
    {
        static string Of(HolderReport r, bool elevated, params string[] names) => Volt.Desktop.ViewModels.HoldersPanel.Tell(r, names, elevated) is var t ? t.Title + "|" + t.Text : "";
        static string T(string key, params object[] args) => Volt.Desktop.Infrastructure.Loc.F(key, args);
        Assert.Equal(T("hold.none") + "|" + T("hold.none.text"), Of(new([], 5, 0, true), false));
        Assert.Equal(T("hold.unknown") + "|" + T("hold.refused", 3), Of(new([], 5, 3, true), false));
        Assert.Equal(T("hold.unknown") + "|" + T("hold.partly", 900), Of(new([], 900, 0, false), true));
        string found = Of(new([new(7, "explorer.exe", 2, @"D:\a"), new(4, "System", 1, @"D:\b")], 5, 1, true), true, "Explorer", "System");
        Assert.StartsWith(T("hold.found", "Explorer, System"), found);
        Assert.Contains(T("hold.explorer"), found);
        Assert.Contains(T("hold.system"), found);
    }

    [Fact]
    public void What_is_not_there_is_no_answer_and_a_large_folder_is_quick()
    {
        var none = Who(Path.Combine(_root, "none.txt"));
        Assert.Equal((0, 1), (none.Holders.Count, none.Refused));
        for (int i = 0; i < 5000; i++) File.WriteAllText(Path.Combine(_root, $"{i}.txt"), "");
        var clock = Stopwatch.StartNew();
        var p = PowerShell($"$f=[IO.File]::Open('{Path.Combine(_root, "77.txt")}','Open','ReadWrite','None')");
        clock.Restart();
        var r = Who(_root);
        output.WriteLine($"HOLD 5000 files in {clock.ElapsedMilliseconds} ms");
        Assert.Equal((5001, true, p.Id), (r.Looked, r.Complete, Assert.Single(r.Holders).Pid));
        Assert.True(clock.Elapsed.TotalSeconds < 8, "asking about each one takes 12 to 20 s");
        Assert.False(FileHolders.Who(_root, TimeSpan.Zero).Complete);
    }
}
