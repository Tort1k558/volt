# How long does the search by content take on a real drive, and what comes out? Reads only; prints numbers, never names.
# Needs administrator rights. Pretends that no file table is left. -Archives: also measures real ZIP files below a folder.
param([Parameter(Mandatory)][string]$Library, [string]$Drive = 'D:', [int]$Sweep = 120, [int]$Limit = 240, [string]$Archives = '', [string]$Log = "$env:TEMP\volt-content-cost.log")
. "$PSScriptRoot\quiet.ps1"
$work = "$env:TEMP\volt-content-cost"; Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory $work -Force | Out-Null
"<Project Sdk=`"Microsoft.NET.Sdk`"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0-windows</TargetFramework><AssemblyName>Volt.Tests</AssemblyName><ImplicitUsings>enable</ImplicitUsings></PropertyGroup><ItemGroup><Reference Include=`"Volt.Windows`"><HintPath>$Library\Volt.Windows.dll</HintPath></Reference></ItemGroup></Project>" | Set-Content "$work\c.csproj" -Encoding utf8
@'
using System.Diagnostics; using Volt.Windows.Recovery;
var o = new StreamWriter(args[0]) { AutoFlush = true };
if (args[4].Length > 0)
{
    int all = 0, right = 0, none = 0; long bytes = 0; var t = Stopwatch.StartNew(); var off = new Dictionary<string, int>();
    foreach (string file in Directory.EnumerateFiles(args[4], "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).Where(f => Path.GetExtension(f).ToLowerInvariant() is ".nupkg" or ".zip" or ".jar" or ".docx" or ".xlsx" or ".apk" or ".whl" or ".vsix").Take(1500))
        try
        {
            using var s = File.OpenRead(file); if (s.Length < 100) continue; long? n = FileCheck.Measure("zip", s); all++; bytes += s.Length;
            if (n == s.Length) right++; else { if (n is null) none++; string k = Path.GetExtension(file) + (n is null ? " not measured" : " other length"); off[k] = off.GetValueOrDefault(k) + 1; }
        }
        catch (IOException) { }
    o.WriteLine($"real archives: {all}, {bytes >> 20} MB, exact {right}, not measured {none}, {t.Elapsed.TotalSeconds:0.0} s; {string.Join(", ", off.Select(x => x.Key + " " + x.Value))}");
}
using var source = new VolumeSource(@"\\.\" + args[1]); var volume = LostVolume.Open(source); var w = Stopwatch.StartNew();
using var finish = new CancellationTokenSource(TimeSpan.FromSeconds(int.Parse(args[2]))); var sweep = FreeSweep.Run(volume, source, (_, _) => { }, default, finish.Token);
o.WriteLine($"swept {sweep.Share:P1} in {w.Elapsed.TotalSeconds:0} s; beginnings: {string.Join(", ", sweep.Starts.GroupBy(s => s.Format).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} {g.Count()}"))}");
w.Restart(); using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(int.Parse(args[3]))); List<LostFile> files = []; double share = 0;
try { files = FileRecovery.Content(volume, source, sweep, [], (p, _) => share = p, stop.Token); } catch (OperationCanceledException) { o.WriteLine($"stopped at {share:P0} of the beginnings"); }
o.WriteLine($"measured in {w.Elapsed.TotalSeconds:0.0} s: {files.Count} files, {files.Sum(f => f.Size) >> 20} MB");
foreach (var g in files.GroupBy(f => f.Extension).OrderByDescending(g => g.Count())) { var s = g.Select(f => f.Size).Order().ToArray(); o.WriteLine($"  {g.Key,-6} {s.Length,6}: under 5 KB {s.Count(x => x < 5000),5}, 5-20 KB {s.Count(x => x is >= 5000 and < 20000),5}, 20-100 KB {s.Count(x => x is >= 20000 and < 100000),5}, over {s.Count(x => x >= 100000),5}, largest {s[^1] >> 20} MB; whole {g.Count(f => f.State == LostState.Whole)}, likely {g.Count(f => f.State == LostState.Likely)}, damaged {g.Count(f => f.State == LostState.Damaged)}"); }
'@ | Set-Content "$work\Program.cs" -Encoding utf8
$b = dotnet build "$work\c.csproj" -c Release -v q --nologo 2>&1
if ($LASTEXITCODE) { $b | Select-String ' error ' | Select-Object -Unique -First 6 | ForEach-Object Line | Set-Content $Log }
else { & (Get-ChildItem "$work\bin" -Recurse -Filter Volt.Tests.exe | Select-Object -First 1).FullName $Log $Drive $Sweep $Limit "$Archives" 2>&1 | Add-Content $Log }
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
