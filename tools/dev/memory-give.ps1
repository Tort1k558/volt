# A program wants 4 GB while the memory test runs: how long does it wait? -Bench: folder with Volt.Bench.dll. Fills the memory,
# so it runs on the servers of GitHub only.
param([Parameter(Mandatory)][string]$Bench, [string]$Title = 'now')
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This fills the memory and runs on the servers of GitHub only.' }
$work = "C:\t\give-$Title"; New-Item -ItemType Directory $work -Force | Out-Null
$references = -join ('Volt.Bench', 'Volt.Core' | ForEach-Object { '<Reference Include="{0}"><HintPath>{1}\{0}.dll</HintPath></Reference>' -f $_, $Bench })
"<Project Sdk=`"Microsoft.NET.Sdk`"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0-windows</TargetFramework><ImplicitUsings>enable</ImplicitUsings><AllowUnsafeBlocks>true</AllowUnsafeBlocks></PropertyGroup><ItemGroup>$references</ItemGroup></Project>" | Set-Content "$work\g.csproj" -Encoding utf8
@"
using System.Diagnostics; using System.Runtime.InteropServices;
if (args[0] == "hog")
{
    var clock = Stopwatch.StartNew(); double worst = 0;
    unsafe { for (int i = 0; i < 64; i++) { double from = clock.Elapsed.TotalMilliseconds; byte* p = (byte*)NativeMemory.Alloc(64 << 20); for (long k = 0; k < 64 << 20; k += 4096) p[k] = 1; worst = Math.Max(worst, clock.Elapsed.TotalMilliseconds - from); } }
    Console.WriteLine("4 GB for the other program after " + clock.Elapsed.TotalSeconds.ToString("0.0") + " s, longest wait for 64 MB " + worst.ToString("0") + " ms"); return;
}
long free = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes - GC.GetGCMemoryInfo().MemoryLoadBytes; { GC.Collect(); free = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes - GC.GetGCMemoryInfo().MemoryLoadBytes; }
using var t = new Volt.Bench.MemoryTest(new Volt.Bench.MemoryTestOptions { Passes = 0, Share = 0.9 }); t.Start(free); Thread.Sleep(5000);
Console.WriteLine("test holds " + (t.AllocatedBytes >> 20) + " MB, locked " + (t.Status().LockedBytes >> 20) + " MB of " + (free >> 20) + " MB free");
var h = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "hog") { UseShellExecute = false })!; if (!h.WaitForExit(240000)) { Console.WriteLine("the other program did not get its memory in 4 minutes"); h.Kill(); } else if (h.ExitCode != 0) Console.WriteLine("the other program crashed: " + h.ExitCode);
Console.WriteLine("afterwards the test holds " + (t.AllocatedBytes >> 20) + " MB, errors " + t.Status().Errors + ", still running " + t.Status().Running); t.Stop();
"@ | Set-Content "$work\Program.cs" -Encoding utf8
dotnet build "$work\g.csproj" -c Release -v q --nologo | Select-String 'error' | Select-Object -First 5 | ForEach-Object Line
$g = (Get-ChildItem "$work\bin" -Recurse -Filter g.exe | Select-Object -First 1).FullName
& $g hog | ForEach-Object { "GIVE without a test: $_" }
& $g test 2>&1 | ForEach-Object { "GIVE ${Title}: $_" }