# How long does File recovery take, and how much memory, on a drive with a great many files? Makes a virtual drive with a letter,
# so it runs on the servers of GitHub only. A third of the files is deleted. A fixed disk keeps what was deleted, like a hard disk.
param([Parameter(Mandatory)][string]$Cli, [Parameter(Mandatory)][string]$FileSystem, [string]$Before = "", [int]$Files = 1000000, [string]$Letter = 'W')
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This makes a drive with a letter and runs on the servers of GitHub only.' }
$place = if ((Get-PSDrive D -ErrorAction SilentlyContinue).Free -gt (Get-PSDrive C).Free) { 'D:' } else { 'C:' }
$work = "$place\t\volt-load"; New-Item -ItemType Directory $work -Force | Out-Null; $disk = "$work\d.vhd"
function Run-DiskScript([string[]]$lines) { $lines | Set-Content "$work\dp.txt" -Encoding ascii; $o = diskpart.exe /s "$work\dp.txt"; if ($LASTEXITCODE) { "diskpart failed: $($o -join ' ')" } }
'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings></PropertyGroup></Project>' | Set-Content "$work\f.csproj" -Encoding utf8
@"
if (args[0] == "check")
{
    // Every file carries its own folder and number at its beginning.
    int right = 0, wrong = 0;
    foreach (string f in Directory.EnumerateFiles(args[1], "a file with*", SearchOption.AllDirectories))
    {
        var head = new byte[40]; int n; using (var s = File.OpenRead(f)) n = s.Read(head); string number = Path.GetFileNameWithoutExtension(f); number = number[(number.LastIndexOf(' ') + 1)..];
        if (System.Text.Encoding.ASCII.GetString(head, 0, n).StartsWith("<" + Path.GetFileName(Path.GetDirectoryName(f))!.Replace("folder ", "") + "/" + number + ">")) right++; else wrong++;
    }
    Console.WriteLine("right content " + right + ", other content " + wrong); return;
}
string root = args[0]; int files = int.Parse(args[1]); var clock = System.Diagnostics.Stopwatch.StartNew();
Parallel.For(0, files / 1000, new ParallelOptions { MaxDegreeOfParallelism = 4 }, d =>
{
    var random = new Random(d); string folder = Path.Combine(root, "group " + d / 40, "folder " + d); Directory.CreateDirectory(folder); var data = new byte[6000];
    for (int i = 0; i < 1000; i++) { if (i % 2 == 0) for (int k = 0; k < data.Length; k++) data[k] = (byte)(97 + random.Next(26)); else random.NextBytes(data); System.Text.Encoding.ASCII.GetBytes("<" + d + "/" + i + ">").CopyTo(data, 0); string name = Path.Combine(folder, "a file with a usual name " + i + (i % 2 == 0 ? ".txt" : ".dat")); File.WriteAllBytes(name, data.AsSpan(0, random.Next(900, 6000)).ToArray()); }
});
// Only now: a new file would take the place of a deleted one in the table at once.
Console.WriteLine(files + " files made in " + (int)clock.Elapsed.TotalSeconds + " s"); int gone = 0;
for (int d = 0; d < files / 1000; d++) for (int i = 0; i < 1000; i += 3) { File.Delete(Path.Combine(root, "group " + d / 40, "folder " + d, "a file with a usual name " + i + (i % 2 == 0 ? ".txt" : ".dat"))); gone++; }
Console.WriteLine(gone + " deleted after " + (int)clock.Elapsed.TotalSeconds + " s");
"@ | Set-Content "$work\Program.cs" -Encoding utf8
dotnet build "$work\f.csproj" -c Release -v q --nologo | Out-Null
$unit = if ($FileSystem -eq 'exfat') { ' unit=32K' } else { ' unit=4096' }; $size = if ($FileSystem -eq 'fat32') { 7900 } else { 14000 }
Run-DiskScript "create vdisk file=`"$disk`" maximum=$size type=fixed", 'attach vdisk', 'create partition primary', "format fs=$FileSystem quick label=voltload$unit", "assign letter=$Letter"
try {
    & (Get-ChildItem "$work\bin" -Recurse -Filter f.exe | Select-Object -First 1).FullName "${Letter}:\" $Files 2>&1 | ForEach-Object { "$_" } | Tee-Object "$work\fill.txt"
    if (-not (Select-String "$work\fill.txt" -Pattern 'deleted after')) { 'BAD the files could not be made and deleted'; exit 1 }
    Write-VolumeCache $Letter -ErrorAction SilentlyContinue; Start-Sleep 5; "in use $([Math]::Round(((Get-PSDrive $Letter).Used) / 1GB, 1)) GB"
    if ($FileSystem -eq 'ntfs') {
        # The map of folders reads the same table. In turns, because the second one may profit from what the first has read.
        foreach ($run in @('before', $Before), @('now', $Cli), @('before', $Before), @('now', $Cli)) {
            if (-not $run[1]) { continue }
            & $run[1] space "${Letter}:\" 2>&1 | Select-String '^table|^file table|^wrong|rror' | ForEach-Object { "SPACE $($run[0]): $($_.Line)" }
        }
    }
    foreach ($run in @(@('before', $Before, 'table'), @('now', $Cli, 'table'), @('now', $Cli, 'content'))) {
        $title, $tool, $mode = $run; if (-not $tool) { continue }
        $a = @("${Letter}:\", 'noshadow'); if ($mode -eq 'content') { $a += 'content' }
        $watch = [Diagnostics.Stopwatch]::StartNew()
        $p = Start-Process $tool -ArgumentList (@('recover') + $a) -PassThru -NoNewWindow -RedirectStandardOutput "$work\o.txt" -RedirectStandardError "$work\e.txt"; $null = $p.Handle; $peak = 0; $private = 0
        while (-not $p.HasExited) { $p.Refresh(); try { $peak = [Math]::Max($peak, $p.PeakWorkingSet64); $private = [Math]::Max($private, $p.PrivateMemorySize64) } catch { }; Start-Sleep -Milliseconds 100; if ($watch.Elapsed.TotalMinutes -gt 25) { $p.Kill(); 'TOO LONG' } }
        "LOAD $FileSystem $title ${mode}: $([Math]::Round($watch.Elapsed.TotalSeconds, 1)) s, peak memory $([int]($peak / 1MB)) MB, private $([int]($private / 1MB)) MB, exit $($p.ExitCode)"
        if (-not (Select-String "$work\o.txt" -Pattern 'found [1-9]\d{4,}')) { "BAD hardly anything was found, the measurement says nothing"; $bad = $true }
        if ($FileSystem -eq 'fat32' -and $mode -eq 'table') {
            # Which file lies where is a guess on FAT32: is it right as often as before?
            & $tool recover "${Letter}:\" "$work\out" noshadow 2>&1 | Select-String '^saved' | ForEach-Object { "    $($_.Line)" }
            "LOAD $FileSystem ${title}: $(& (Get-ChildItem "$work\bin" -Recurse -Filter f.exe | Select-Object -First 1).FullName check "$work\out\files")"; cmd /c rmdir /s /q "$work\out"
        }
        Get-Content "$work\o.txt", "$work\e.txt" | Where-Object { $_ } | ForEach-Object { "    $_" }
    }
}
finally { Run-DiskScript "select vdisk file=`"$disk`"", 'detach vdisk'; Start-Sleep 1; Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
if ($bad) { exit 1 }
