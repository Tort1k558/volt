# How long do all checks take together, and which are the slowest? Runs them three times in a fresh process.
# -Library: folder with Volt.Windows.dll and Volt.Core.dll. An older build without times for each check shows only the sum.
param([Parameter(Mandatory)][string]$Library, [string]$Title = 'now')
$work = "$env:TEMP\volt-health-$Title"; New-Item -ItemType Directory $work -Force | Out-Null
$packages = (Get-Content "$PSScriptRoot\..\..\Directory.Packages.props") -join "`n"
function Package($name) { $v = [regex]::Match($packages, "Include=`"$([regex]::Escape($name))`" Version=`"([^`"]+)`"").Groups[1].Value; "<PackageReference Include=`"$name`" Version=`"$v`"/>" }
$references = 'Volt.Windows', 'Volt.Core' | ForEach-Object { "<Reference Include=`"$_`"><HintPath>$Library\$_.dll</HintPath></Reference>" }
"<Project Sdk=`"Microsoft.NET.Sdk`"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0-windows</TargetFramework><ImplicitUsings>enable</ImplicitUsings></PropertyGroup><ItemGroup>$references$(Package 'System.Management')$(Package 'System.Diagnostics.EventLog')</ItemGroup></Project>" | Set-Content "$work\h.csproj" -Encoding utf8
@'
using System.Diagnostics;
using Volt.Windows.Inventory;
var begin = Stopwatch.StartNew();
var snapshot = InventoryService.Capture(false);
Console.WriteLine($"parts of the PC: {begin.Elapsed.TotalSeconds:0.00} s");
for (int run = 1; run <= 3; run++)
{
    var clock = Stopwatch.StartNew(); var before = Process.GetCurrentProcess().TotalProcessorTime;
    var items = HealthCheck.Run(snapshot, DriverInventory.Read());
    var used = Process.GetCurrentProcess().TotalProcessorTime - before;
    Console.WriteLine($"run {run}: {clock.Elapsed.TotalSeconds:0.00} s, {used.TotalSeconds:0.00} s of processor time, {items.Count} findings");
    if (typeof(HealthCheck).GetProperty("LastTimes")?.GetValue(null) is IReadOnlyList<(string Name, double Seconds)> times)
        Console.WriteLine("   " + string.Join(", ", times.OrderByDescending(t => t.Seconds).Take(12).Select(t => $"{t.Name} {t.Seconds:0.00}")) + $"; one after the other {times.Sum(t => t.Seconds):0.0} s");
    if (run == 1) foreach (var i in items) Console.WriteLine($"   {i.Level,-10} {i.Key} [{string.Join(" | ", i.Args)}]");
}
'@ | Set-Content "$work\Program.cs" -Encoding utf8
$b = dotnet build "$work\h.csproj" -c Release -v q --nologo 2>&1; if ($LASTEXITCODE) { $b | Select-String ' error ' | Select-Object -Unique -First 8 | ForEach-Object Line; exit 1 }
"== $Title"; & (Get-ChildItem "$work\bin" -Recurse -Filter h.exe | Select-Object -First 1).FullName
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
