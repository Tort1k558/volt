# What does it cost to examine one stutter? Needs administrator rights. Fills the black box with whatever the PC does,
# saves it like Volt does during a game and reads it a few times. -Library: folder with Volt.Windows.dll and Volt.Core.dll.
param([Parameter(Mandatory)][string]$Library, [int]$Fill = 25, [string]$Etl = '', [string]$Log = "$env:TEMP\volt-trace-read.log")
. "$PSScriptRoot\quiet.ps1"
$work = "$env:TEMP\volt-trace-read"; Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory $work -Force | Out-Null
$te = (Select-String "$PSScriptRoot\..\..\Directory.Packages.props" -Pattern 'TraceEvent" Version="([^"]+)"').Matches[0].Groups[1].Value
"<Project Sdk=`"Microsoft.NET.Sdk`"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0-windows</TargetFramework><AssemblyName>Volt.Tests</AssemblyName><ImplicitUsings>enable</ImplicitUsings></PropertyGroup><ItemGroup><Reference Include=`"Volt.Windows`"><HintPath>$Library\Volt.Windows.dll</HintPath></Reference><Reference Include=`"Volt.Core`"><HintPath>$Library\Volt.Core.dll</HintPath></Reference><PackageReference Include=`"Microsoft.Diagnostics.Tracing.TraceEvent`" Version=`"$te`"/></ItemGroup></Project>" | Set-Content "$work\t.csproj" -Encoding utf8
@'
using System.Diagnostics; using Volt.Core.Analysis; using Volt.Windows.Latency;
var o = new StreamWriter(args[0]) { AutoFlush = true }; string dir = args[1]; RawTrace trace;
using (var box = new FlightRecorder(64)) { box.Start(); Thread.Sleep(int.Parse(args[2]) * 1000); var s = Stopwatch.StartNew(); trace = box.Save(Path.Combine(dir, "x.etl"))!; o.WriteLine($"saving {s.ElapsedMilliseconds} ms, {new FileInfo(trace.File).Length >> 20} MB"); }
for (int i = 0; i < 4; i++)
{
    long a = GC.GetTotalAllocatedBytes(); double c = Environment.CpuUsage.TotalTime.TotalSeconds; var w = Stopwatch.StartNew();
    var data = FlightRecorder.Read(trace); double read = w.Elapsed.TotalSeconds, cpu = Environment.CpuUsage.TotalTime.TotalSeconds - c; w.Restart(); c = Environment.CpuUsage.TotalTime.TotalSeconds;
    var busiest = data.Threads.Values.GroupBy(t => t.Process).Where(g => g.Key > 4).OrderByDescending(g => g.Count()).First().Key;
    FreezeExplainer.Explain(data, busiest, 0, 40, (data.End - data.Start) / 2);
    o.WriteLine($"read {read:0.00} s with {cpu:0.00} s of processor, examined {w.Elapsed.TotalSeconds:0.00} s with {Environment.CpuUsage.TotalTime.TotalSeconds - c:0.00} s; {(GC.GetTotalAllocatedBytes() - a) >> 20} MB allocated; {data.Switches.Count:N0} switches, {data.Readies.Count:N0} wake-ups, {data.Disk.Count:N0} drive, {(data.End - data.Start) / 1000:0.0} s; working set {Environment.WorkingSet >> 20} MB");
}
File.Delete(trace.File);
'@ | Set-Content "$work\Program.cs" -Encoding utf8
$b = dotnet build "$work\t.csproj" -c Release -v q --nologo 2>&1
if ($LASTEXITCODE) { $b | Select-String ' error ' | Select-Object -Unique -First 6 | ForEach-Object Line | Set-Content $Log }
else { & (Get-ChildItem "$work\bin" -Recurse -Filter Volt.Tests.exe | Select-Object -First 1).FullName $Log $work $Fill 2>&1 | Add-Content $Log }
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
