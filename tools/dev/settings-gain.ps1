# What do the settings that promise speed really bring? Each is measured several times in turn with and without it, so that a server that gets
# faster or slower meanwhile does not decide the result. CHANGES WINDOWS: for the disposable servers of GitHub only.
param([ValidateSet('defender', 'search', 'plan', 'rest')][string]$Part = 'rest', [int]$Rounds = 4)
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This changes Windows and runs on the servers of GitHub only.' }
$ErrorActionPreference = 'Continue'
$os = Get-CimInstance Win32_OperatingSystem; "== $($os.Caption) $($os.BuildNumber), $([Environment]::ProcessorCount) threads, $([Math]::Round($os.TotalVisibleMemorySize / 1MB)) GB"
function Middle($v) { $s = @($v | Sort-Object); if ($s.Count % 2) { $s[($s.Count - 1) / 2] } else { ($s[$s.Count / 2 - 1] + $s[$s.Count / 2]) / 2 } }
function Show($name, $unit, $with, $without) { if (-not @($with).Count -or -not @($without).Count) { "${name}: not measured"; return }; '{0,-44} without {1,8:0.00}  with the setting {2,8:0.00} {3}  ({4:+0.0;-0.0} %)   [{5}] [{6}]' -f $name, (Middle $without), (Middle $with), $unit, (100 * ((Middle $with) / (Middle $without) - 1)), (($without | ForEach-Object { '{0:0.00}' -f $_ }) -join ' '), (($with | ForEach-Object { '{0:0.00}' -f $_ }) -join ' ') }
$env:MSBUILDDISABLENODEREUSE = '1'
function Build { $p = Start-Process dotnet "build $w\app\app.csproj -v q --nologo -p:UseSharedCompilation=false" -PassThru -WindowStyle Hidden -RedirectStandardOutput "$w\build.txt"; if (-not $p.WaitForExit(120000)) { Stop-Process -Id $p.Id -Force; 'the build hangs' } }
function Cpu($names) { [double](Get-Process -Name $names -ErrorAction SilentlyContinue | Measure-Object CPU -Sum).Sum }
$w = 'C:\gain'; New-Item -ItemType Directory $w -Force | Out-Null

if ($Part -eq 'defender') {
Write-Host '#### Defender'
# The servers leave whole drives out; then nothing would be measured.
foreach ($e in @((Get-MpPreference).ExclusionPath)) { Remove-MpPreference -ExclusionPath $e -ErrorAction SilentlyContinue }
Set-MpPreference -DisableRealtimeMonitoring $false -DisableBehaviorMonitoring $false -DisableIOAVProtection $false -ErrorAction SilentlyContinue
Start-Sleep 10; $s = Get-MpComputerStatus -ErrorAction SilentlyContinue
"real-time protection can be turned on: $($s.RealTimeProtectionEnabled), on access: $($s.OnAccessProtectionEnabled), tamper protection: $($s.IsTamperProtected), exclusions left: [$((Get-MpPreference).ExclusionPath -join '; ')]"
if ($s.RealTimeProtectionEnabled) {
    $src = "$w\src"; New-Item -ItemType Directory $src -Force | Out-Null
    Get-ChildItem C:\Windows\System32 -File -Filter *.dll -ErrorAction SilentlyContinue | Where-Object Length -lt 400kb | Select-Object -First 1500 | Copy-Item -Destination $src -ErrorAction SilentlyContinue
    Get-ChildItem $src | ForEach-Object { $_.IsReadOnly = $false }
    $one = [byte[]]::new(64MB); [Random]::new(1).NextBytes($one); $big = [IO.File]::Create("$w\big.bin"); foreach ($i in 1..32) { $big.Write($one, 0, $one.Length) }; $big.Dispose()
    New-Item -ItemType Directory "$w\app" -Force | Out-Null
    '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>' | Set-Content "$w\app\app.csproj"
    'System.Console.WriteLine("ok");' | Set-Content "$w\app\Main.cs"
    1..400 | ForEach-Object { "namespace A; public class C$_ { public int F(int x) { int s = 0; for (int i = 0; i < x; i++) s += i * $_; return s; } }" | Set-Content "$w\app\C$_.cs" }
    $exe = "$w\app\bin\Debug\net10.0\app.exe"; Build
    if (-not (Test-Path $exe)) { 'the test program was not built:'; Get-Content "$w\build.txt" -TotalCount 8 }
    $small = @{ on = @(); off = @() }; $large = @{ on = @(); off = @() }; $build = @{ on = @(); off = @() }; $start = @{ on = @(); off = @() }; $cpu = @{ on = @(); off = @() }
    foreach ($r in 1..$Rounds) {
        foreach ($m in $(if ($r % 2) { 'on', 'off' } else { 'off', 'on' })) {
            Set-MpPreference -DisableRealtimeMonitoring ($m -eq 'off'); Start-Sleep 8
            if ((Get-MpComputerStatus).RealTimeProtectionEnabled -ne ($m -eq 'on')) { "could not switch to $m"; continue }
            $c = Cpu 'MsMpEng'
            # New contents each time: Defender remembers files it has seen.
            Get-ChildItem $src | ForEach-Object { $f = [IO.File]::Open($_.FullName, 'Append'); $f.WriteByte($r); $f.WriteByte([byte]($m.Length)); $f.Dispose() }
            $t = Measure-Command { Copy-Item $src "$w\copy" -Recurse }; $small[$m] += $t.TotalSeconds; Remove-Item "$w\copy" -Recurse -Force
            $t = Measure-Command { Copy-Item "$w\big.bin" "$w\big2.bin" }; $large[$m] += $t.TotalSeconds; Remove-Item "$w\big2.bin" -Force
            Remove-Item "$w\app\bin", "$w\app\obj" -Recurse -Force -ErrorAction SilentlyContinue
            $t = Measure-Command { Build }; $build[$m] += $t.TotalSeconds
            if (Test-Path $exe) { $t = Measure-Command { foreach ($i in 1..20) { & $exe | Out-Null } }; $start[$m] += $t.TotalSeconds }
            $cpu[$m] += (Cpu 'MsMpEng') - $c
        }
    }
    Show 'copy 1,500 small programs' 's' $small.off $small.on
    Show 'copy one file of 2 GB' 's' $large.off $large.on
    Show 'build a program of 400 files' 's' $build.off $build.on
    Show 'start a program 20 times' 's' $start.off $start.on
    "processor time of Defender in these tasks, s: [$(($cpu.on | ForEach-Object { '{0:0.0}' -f $_ }) -join ' ')]"
}
Set-MpPreference -DisableRealtimeMonitoring $true -ErrorAction SilentlyContinue

}
if ($Part -eq 'search') {
Write-Host '#### Search index'
$service = Get-Service WSearch -ErrorAction SilentlyContinue
if (-not $service) { 'there is no search service here' } else {
    Set-Service WSearch -StartupType Manual; Start-Service WSearch -ErrorAction SilentlyContinue; Start-Sleep 60
    $indexers = 'SearchIndexer', 'SearchProtocolHost', 'SearchFilterHost'
    function Written { [double](Get-CimInstance Win32_Process -Filter "Name LIKE 'Search%Host.exe' OR Name='SearchIndexer.exe'" | Measure-Object WriteTransferCount -Sum).Sum }
    "service: $((Get-Service WSearch).Status), processes: $(@(Get-Process $indexers -ErrorAction SilentlyContinue).Count)"
    # Processes that end take their times with them, so these numbers are the least it can have been.
    $c = Cpu $indexers; $b = Written; Start-Sleep 60; 'nothing happens, 60 s: processor {0:0.00} s, written {1:0.0} MB' -f ((Cpu $indexers) - $c), (((Written) - $b) / 1MB)
    $place = "$env:USERPROFILE\Documents\gain"; $with = @(); $without = @()
    foreach ($r in 1..2) {
        foreach ($m in 'on', 'off') {
            if ($m -eq 'off') { Stop-Service WSearch -Force -ErrorAction SilentlyContinue } else { Start-Service WSearch -ErrorAction SilentlyContinue; Start-Sleep 20 }
            New-Item -ItemType Directory $place -Force | Out-Null; $c = Cpu $indexers; $b = Written
            $t = Measure-Command { foreach ($i in 1..3000) { [IO.File]::WriteAllText("$place\note$i.txt", "Note $i of round $r " + ('lorem ipsum dolor sit amet ' * 60)) } }
            if ($m -eq 'on') { $with += $t.TotalSeconds; Start-Sleep 90; 'after 3,000 new documents, 90 s: processor {0:0.0} s, written {1:0.0} MB' -f ((Cpu $indexers) - $c), (((Written) - $b) / 1MB) } else { $without += $t.TotalSeconds }
            Remove-Item $place -Recurse -Force
        }
    }
    Show 'write 3,000 documents' 's' $without $with
    Stop-Service WSearch -Force -ErrorAction SilentlyContinue
}

}
if ($Part -eq 'plan') {
Write-Host '#### Power plan'
Add-Type -TypeDefinition @'
using System; using System.Diagnostics; using System.Threading;
public static class Pace {
  static double sink;
  static void Work(int n) { double x = 1; for (int i = 0; i < n; i++) x = x * 1.0000001 + 0.1; sink += x; }
  public static double Long() { var c = Stopwatch.StartNew(); for (int i = 0; i < 40; i++) Work(10000000); return c.Elapsed.TotalSeconds; }
  // Short work after a rest, as in a game between two frames: here a processor that slows down and has to wake up shows.
  public static double Short() { var c = new Stopwatch(); for (int i = 0; i < 300; i++) { Thread.Sleep(5); c.Start(); Work(200000); c.Stop(); } return c.Elapsed.TotalMilliseconds / 300; }
}
'@
$null = [Pace]::Long(); $balanced = '381b4222-f694-41f0-9685-ff5bb260df2e'; $high = '8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c'
$before = (powercfg /getactivescheme) -replace '.*GUID: (\S+).*', '$1'
$l = @{ h = @(); b = @() }; $q = @{ h = @(); b = @() }
foreach ($r in 1..($Rounds + 1)) { foreach ($m in $(if ($r % 2) { 'h', 'b' } else { 'b', 'h' })) { powercfg /setactive $(if ($m -eq 'h') { $high } else { $balanced }); Start-Sleep 3; $l[$m] += [Pace]::Long(); $q[$m] += [Pace]::Short() } }
powercfg /setactive $before
Show 'long work, one thread' 's' $l.h $l.b
Show 'short work after a rest' 'ms' $q.h $q.b

}
if ($Part -eq 'rest') {
Write-Host '#### Telemetry service'
$id = (Get-CimInstance Win32_Service -Filter "Name='DiagTrack'").ProcessId
if ($id) { $p = Get-Process -Id $id; 'DiagTrack: running {0:0} min, processor {1:0.00} s, memory {2:0.0} MB private' -f ((Get-Date) - $p.StartTime).TotalMinutes, $p.CPU, ($p.PrivateMemorySize64 / 1MB); $c = $p.CPU; Start-Sleep 60; $p.Refresh(); 'nothing happens, 60 s: processor {0:0.00} s' -f ($p.CPU - $c) } else { 'DiagTrack does not run here' }

Write-Host '#### Memory integrity'
$g = Get-CimInstance -Namespace root\Microsoft\Windows\DeviceGuard Win32_DeviceGuard -ErrorAction SilentlyContinue
"virtualization-based security: $($g.VirtualizationBasedSecurityStatus), running: $($g.SecurityServicesRunning -join ',') (2 = memory integrity); changing it needs a restart, and the servers do not survive one"
Write-Host '#### Hibernation'
powercfg /hibernate on 2>&1 | Select-Object -First 2
}
Remove-Item $w -Recurse -Force -ErrorAction SilentlyContinue
exit 0
