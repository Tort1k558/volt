# How long does File recovery take, and how much memory, on a drive with a great many files? Makes a virtual drive with a letter,
# so it runs on the servers of GitHub only. A third of the files is deleted. A fixed disk keeps what was deleted, like a hard disk.
param([Parameter(Mandatory)][string]$Cli, [Parameter(Mandatory)][string]$FileSystem, [int]$Files = 1000000, [string]$Letter = 'W')
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This makes a drive with a letter and runs on the servers of GitHub only.' }
$place = if ((Get-PSDrive D -ErrorAction SilentlyContinue).Free -gt (Get-PSDrive C).Free) { 'D:' } else { 'C:' }
$work = "$place\t\volt-load"; New-Item -ItemType Directory $work -Force | Out-Null; $disk = "$work\d.vhd"
function Run-DiskScript([string[]]$lines) { $lines | Set-Content "$work\dp.txt" -Encoding ascii; $o = diskpart.exe /s "$work\dp.txt"; if ($LASTEXITCODE) { "diskpart failed: $($o -join ' ')" } }
'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings></PropertyGroup></Project>' | Set-Content "$work\f.csproj" -Encoding utf8
@"
string root = args[0]; int files = int.Parse(args[1]); var clock = System.Diagnostics.Stopwatch.StartNew();
Parallel.For(0, files / 1000, new ParallelOptions { MaxDegreeOfParallelism = 4 }, d =>
{
    var random = new Random(d); string folder = Path.Combine(root, "group " + d / 40, "folder " + d); Directory.CreateDirectory(folder); var data = new byte[6000];
    for (int i = 0; i < 1000; i++) { random.NextBytes(data); string name = Path.Combine(folder, "a file with a usual name " + i + (i % 2 == 0 ? ".txt" : ".dat")); File.WriteAllBytes(name, data.AsSpan(0, random.Next(900, 6000)).ToArray()); }
});
// Only now: a new file would take the place of a deleted one in the table at once.
Console.WriteLine(files + " files made in " + (int)clock.Elapsed.TotalSeconds + " s"); int gone = 0;
foreach (string folder in Directory.GetDirectories(root, "folder *", SearchOption.AllDirectories)) for (int i = 0; i < 1000; i += 3) { File.Delete(Path.Combine(folder, "a file with a usual name " + i + (i % 2 == 0 ? ".txt" : ".dat"))); gone++; }
Console.WriteLine(gone + " deleted after " + (int)clock.Elapsed.TotalSeconds + " s");
"@ | Set-Content "$work\Program.cs" -Encoding utf8
dotnet build "$work\f.csproj" -c Release -v q --nologo | Out-Null
$unit = if ($FileSystem -eq 'fat32') { ' unit=4096' } else { '' }; $size = if ($FileSystem -eq 'fat32') { 7900 } else { 14000 }
Run-DiskScript "create vdisk file=`"$disk`" maximum=$size type=fixed", 'attach vdisk', 'create partition primary', "format fs=$FileSystem quick label=voltload$unit", "assign letter=$Letter"
try {
    & (Get-ChildItem "$work\bin" -Recurse -Filter f.exe | Select-Object -First 1).FullName "${Letter}:\" $Files
    Write-VolumeCache $Letter -ErrorAction SilentlyContinue; Start-Sleep 5; "in use $([Math]::Round(((Get-PSDrive $Letter).Used) / 1GB, 1)) GB"
    foreach ($mode in 'table', 'content') {
        $a = @("${Letter}:\", 'noshadow'); if ($mode -eq 'content') { $a += 'content' }
        $watch = [Diagnostics.Stopwatch]::StartNew()
        $p = Start-Process $Cli -ArgumentList (@('recover') + $a) -PassThru -NoNewWindow -RedirectStandardOutput "$work\o.txt" -RedirectStandardError "$work\e.txt"; $null = $p.Handle; $peak = 0; $private = 0
        while (-not $p.HasExited) { $p.Refresh(); try { $peak = [Math]::Max($peak, $p.PeakWorkingSet64); $private = [Math]::Max($private, $p.PrivateMemorySize64) } catch { }; Start-Sleep -Milliseconds 100; if ($watch.Elapsed.TotalMinutes -gt 25) { $p.Kill(); 'TOO LONG' } }
        "LOAD $FileSystem ${mode}: $([Math]::Round($watch.Elapsed.TotalSeconds, 1)) s, peak memory $([int]($peak / 1MB)) MB, private $([int]($private / 1MB)) MB, exit $($p.ExitCode)"
        Get-Content "$work\o.txt", "$work\e.txt" | Where-Object { $_ } | ForEach-Object { "    $_" }
    }
}
finally { Run-DiskScript "select vdisk file=`"$disk`"", 'detach vdisk'; Start-Sleep 1; Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }