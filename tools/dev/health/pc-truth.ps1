# Is what "My PC" and "Drive speed" show true? Volt beside other sources (Coreinfo by Sysinternals, the raw SMBIOS table, diskpart) and its
# drive speed beside DiskSpd by Microsoft with the same settings, in turns. Writes some GB to the drive, so on the servers of GitHub only.
# About ten minutes. -Build: only build the program into C:\volt-show\out.
param([switch]$Build, [int]$Rounds = 4, [string]$Folder = 'D:\volt-speed')
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This loads the drive and runs on the servers of GitHub only.' }
$repo = (Resolve-Path "$PSScriptRoot\..\..\..").Path; $w = 'C:\volt-show'; New-Item -ItemType Directory "$w\p" -Force | Out-Null; Copy-Item "$PSScriptRoot\show.cs.txt" "$w\p\Program.cs"
"<Project Sdk=`"Microsoft.NET.Sdk`"><PropertyGroup><OutputType>Exe</OutputType><AssemblyName>Volt.Tests</AssemblyName><TargetFramework>net10.0-windows</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><RuntimeIdentifier>win-x64</RuntimeIdentifier><SelfContained>true</SelfContained></PropertyGroup><ItemGroup><ProjectReference Include=`"$repo\src\Volt.Windows\Volt.Windows.csproj`"/><ProjectReference Include=`"$repo\src\Volt.Bench\Volt.Bench.csproj`"/></ItemGroup></Project>" | Set-Content "$w\p\show.csproj" -Encoding utf8
$b = dotnet publish "$w\p\show.csproj" -c Release -o "$w\out" -v q --nologo 2>&1; if ($LASTEXITCODE) { $b | Select-String 'error' | Select-Object -Unique -First 8 | ForEach-Object Line; exit 1 }
if ($Build) { exit 0 }
$exe = "$w\out\Volt.Tests.exe"
'---- Volt'; & $exe show
'---- other sources'
try { Invoke-WebRequest 'https://download.sysinternals.com/files/Coreinfo.zip' -OutFile "$w\c.zip" -TimeoutSec 60; Expand-Archive "$w\c.zip" "$w\c" -Force; & "$w\c\Coreinfo64.exe" -accepteula -nobanner -c -s -l 2>$null | Where-Object { $_.Trim() } } catch { "Coreinfo: $_" }
$raw = (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Services\mssmbios\Data').SMBiosData; $i = 8
while ($i + 4 -lt $raw.Length) { $type = $raw[$i]; $len = $raw[$i + 1]; if ($len -lt 4) { break }
    if ($type -eq 17) { $size = [BitConverter]::ToUInt16($raw, $i + 12); if ($size -eq 0x7FFF) { $size = [BitConverter]::ToUInt32($raw, $i + 28) }; "SMBIOS module: $size MB, speed $(if ($len -gt 22) { [BitConverter]::ToUInt16($raw, $i + 21) }), configured $(if ($len -gt 33) { [BitConverter]::ToUInt16($raw, $i + 32) })" }
    if ($type -eq 4) { "SMBIOS processor: cores $($raw[$i + 35]), threads $($raw[$i + 37]), now $([BitConverter]::ToUInt16($raw, $i + 22)) MHz" }
    $i += $len; while ($i + 1 -lt $raw.Length -and ($raw[$i] -ne 0 -or $raw[$i + 1] -ne 0)) { $i++ }; $i += 2 }
'list disk', 'list volume' | Set-Content "$w\dp.txt" -Encoding ascii; diskpart /s "$w\dp.txt" | Where-Object { $_ -match 'Disk|Volume' }
cmd /c ver; "screen: $(Add-Type -AssemblyName System.Windows.Forms; [Windows.Forms.Screen]::AllScreens | ForEach-Object { "$($_.Bounds.Width)x$($_.Bounds.Height)" })"
netsh interface show interface | Where-Object { $_.Trim() }
'---- drive speed, MB/s, 1 GB file, 5 s, same requests: first Volt, then DiskSpd, in turns'
Invoke-WebRequest 'https://github.com/microsoft/diskspd/releases/latest/download/DiskSpd.ZIP' -OutFile "$w\d.zip" -TimeoutSec 60; Expand-Archive "$w\d.zip" "$w\d" -Force; $ds = "$w\d\amd64\diskspd.exe"
New-Item -ItemType Directory $Folder -Force | Out-Null; $all = @{}
$lines = [ordered]@{ 'SEQ1M Q8T1' = '-b1M', '-o8'; 'SEQ1M Q1T1' = '-b1M', '-o1'; 'RND4K Q32T1' = '-b4K', '-o32', '-r4K'; 'RND4K Q1T1' = '-b4K', '-o1', '-r4K' }
function Keep($key, $value) { if (-not $all[$key]) { $all[$key] = @() }; $all[$key] += [double]$value }
# Filled with random data as the file of Volt is. A file that DiskSpd only creates ("-c") holds nothing yet, and a virtual drive answers for
# such places without reading: that made random reading look almost three times as fast.
function New-Filled($file) { $r = [Random]::new(5); $b = [byte[]]::new(1MB); $s = [IO.File]::Create($file); foreach ($k in 1..1024) { $r.NextBytes($b); $s.Write($b, 0, $b.Length) }; $s.Flush($true); $s.Dispose() }
function Ask($key, $file, [string[]]$more) { foreach ($l in $lines.Keys) { foreach ($m in 'read', 'write') {
    if ($more -and $m -eq 'write') { continue } # only reading differs
    if ($more) { Remove-Item $file -ErrorAction SilentlyContinue }
    [xml]$x = & $ds -t1 -d5 -W1 -C0 -Sh -L -Z1M "-w$(if ($m -eq 'read') { 0 } else { 100 })" $more $lines[$l] -Rxml $file
    $sum = ($x.Results.TimeSpan.Thread.Target.BytesCount | ForEach-Object { [double]$_ } | Measure-Object -Sum).Sum; Keep "$l|$m|$key" ($sum / [double]$x.Results.TimeSpan.TestTimeSeconds / 1e6) } } }
function Ask-Volt { & $exe speed $Folder | ForEach-Object { $p = $_ -split '\|'; Keep "$($p[0])|read|volt" $p[1]; Keep "$($p[0])|write|volt" $p[3] } }
foreach ($n in 1..$Rounds) {
    if ($n % 2) { Ask-Volt }
    New-Filled "$Folder\filled.dat"; Ask 'diskspd' "$Folder\filled.dat"; Remove-Item "$Folder\filled.dat"
    if (-not ($n % 2)) { Ask-Volt }
}
Ask 'empty' "$Folder\empty.dat" @('-c1G')
Remove-Item $Folder -Recurse -Force
function Mid($v) { $s = @($v | Sort-Object); ($s[[int][Math]::Floor(($s.Count - 1) / 2)] + $s[[int][Math]::Ceiling(($s.Count - 1) / 2)]) / 2 }
foreach ($l in $lines.Keys) { foreach ($m in 'read', 'write') { $v = $all["$l|$m|volt"]; $o = $all["$l|$m|diskspd"]
    '{0,-12} {1,-5} Volt {2,7:0.0} ({3:0.0}-{4:0.0})  DiskSpd {5,7:0.0} ({6:0.0}-{7:0.0})  difference {8:+0.0;-0.0} %' -f $l, $m, (Mid $v), ($v | Measure-Object -Min).Minimum, ($v | Measure-Object -Max).Maximum, (Mid $o), ($o | Measure-Object -Min).Minimum, ($o | Measure-Object -Max).Maximum, (100 * ((Mid $v) / (Mid $o) - 1)) } }
"random reading by DiskSpd of a file that was only created, not filled: Q32 $('{0:0.0}' -f $all['RND4K Q32T1|read|empty'][0]), Q1 $('{0:0.0}' -f $all['RND4K Q1T1|read|empty'][0]) MB/s"
