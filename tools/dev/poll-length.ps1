# Do the sensors ever take long to answer? Owners of a Radeon RX 6800 XT and a Gigabyte board report a hitch of a second every
# few minutes while a program reads the sensors through the same library (LibreHardwareMonitor #992, FanControl #1569).
# Updates every device once a second, as Volt does, and notes how long each took. Needs administrator rights; loads nothing.
# A long answer here is a suspicion only: whether a game hitches at that moment can be seen in a game alone.
param([int]$Minutes = 15, [string]$Log = "$env:TEMP\volt-poll-length.log")
. "$PSScriptRoot\quiet.ps1"
$work = "$env:TEMP\volt-poll-length"; Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory $work | Out-Null; Remove-Item $Log -ErrorAction SilentlyContinue
$version = (Select-String "$PSScriptRoot\..\..\Directory.Packages.props" -Pattern 'LibreHardwareMonitorLib" Version="([^"]+)"').Matches[0].Groups[1].Value
"<Project Sdk=`"Microsoft.NET.Sdk`"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0-windows</TargetFramework><ImplicitUsings>enable</ImplicitUsings></PropertyGroup><ItemGroup><PackageReference Include=`"LibreHardwareMonitorLib`" Version=`"$version`"/></ItemGroup></Project>" | Set-Content "$work\p.csproj" -Encoding utf8
@'
using System.Diagnostics; using LibreHardwareMonitor.Hardware;
using var o = new StreamWriter(args[0]) { AutoFlush = true };
var pc = new Computer { IsCpuEnabled = true, IsGpuEnabled = true, IsMotherboardEnabled = true, IsMemoryEnabled = true }; pc.Open();
var devices = new List<IHardware>(); void Add(IHardware h) { devices.Add(h); foreach (var s in h.SubHardware) Add(s); } foreach (var h in pc.Hardware) Add(h);
var times = devices.ToDictionary(d => d, _ => new List<double>()); var end = DateTime.UtcNow.AddMinutes(int.Parse(args[1]));
foreach (var d in devices) d.Update(); // the first one also sets things up
while (DateTime.UtcNow < end)
{
    var round = Stopwatch.StartNew();
    foreach (var d in devices)
    {
        long a = Stopwatch.GetTimestamp(); d.Update(); double ms = Stopwatch.GetElapsedTime(a).TotalMilliseconds; times[d].Add(ms);
        if (ms > 50 && ms > times[d].Order().ElementAt(times[d].Count / 2) * 5) o.WriteLine($"{DateTime.Now:HH:mm:ss} {d.HardwareType} {d.Name}: {ms:0} ms");
    }
    var left = TimeSpan.FromSeconds(1) - round.Elapsed; if (left > TimeSpan.Zero) Thread.Sleep(left);
}
foreach (var (d, l) in times) { l.Sort(); o.WriteLine($"{d.HardwareType,-12} {d.Name}: {l.Count} times, median {l[l.Count / 2]:0.0} ms, 99 % {l[(int)(l.Count * .99)]:0.0}, longest {l[^1]:0.0}"); }
pc.Close();
'@ | Set-Content "$work\Program.cs" -Encoding utf8
$b = dotnet build "$work\p.csproj" -c Release -v q --nologo 2>&1
if ($LASTEXITCODE) { $b | Select-String ' error ' | Select-Object -Unique -First 5 | ForEach-Object Line | Set-Content $Log }
else { & (Get-ChildItem "$work\bin" -Recurse -Filter p.exe | Select-Object -First 1).FullName $Log $Minutes 2>&1 | Add-Content "$Log.err" }
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
