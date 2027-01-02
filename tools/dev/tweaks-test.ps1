# Every setting of "Windows settings" for real: applied, undone, and Windows compared with what it was, by its own tools and not
# by the code of Volt. CHANGES WINDOWS, so it refuses to run anywhere but on the disposable servers of GitHub.
# -Older: folder of an earlier version. What it has applied and noted has to come back with this one, and the other way round.
param([Parameter(Mandatory)][string]$Library, [string]$Older = '')
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This changes Windows and runs on the servers of GitHub only.' }
$ErrorActionPreference = 'Continue'
$management = (Select-String "$PSScriptRoot\..\..\Directory.Packages.props" -Pattern 'Include="System\.Management" Version="([^"]+)"').Matches[0].Groups[1].Value
$work = "$env:TEMP\volt-tweaks"; New-Item -ItemType Directory $work -Force | Out-Null
"<Project Sdk=`"Microsoft.NET.Sdk`"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0-windows</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup><ItemGroup><Reference Include=`"Volt.Windows`"><HintPath>$Library\Volt.Windows.dll</HintPath></Reference><Reference Include=`"Volt.Core`"><HintPath>$Library\Volt.Core.dll</HintPath></Reference><PackageReference Include=`"System.Management`" Version=`"$management`"/></ItemGroup></Project>" | Set-Content "$work\t.csproj" -Encoding utf8
Copy-Item "$PSScriptRoot\tweaks.cs.txt" "$work\Program.cs"
$b = dotnet build "$work\t.csproj" -c Release -v q --nologo 2>&1; if ($LASTEXITCODE) { $b | Select-String ' error ' | Select-Object -Unique -First 6 | ForEach-Object Line; exit 1 }
$exe = (Get-ChildItem "$work\bin" -Recurse -Filter t.exe | Select-Object -First 1).FullName
$keys = 'HKCU\System\GameConfigStore', 'HKCU\Software\Microsoft', 'HKCU\Software\Policies', 'HKCU\Control Panel', 'HKLM\SOFTWARE\Policies', 'HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies',
    'HKLM\SOFTWARE\Microsoft\WindowsUpdate\UX', 'HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers', 'HKLM\SYSTEM\CurrentControlSet\Control\Power', 'HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Power', 'HKLM\SYSTEM\CurrentControlSet\Control\DeviceGuard', 'HKLM\SOFTWARE\Microsoft\Windows Defender\Real-Time Protection'
function Look {
    $all = @{}
    foreach ($k in $keys) {
        reg.exe export $k "$work\k.reg" /y 2>&1 | Out-Null; $path = ''
        if (Test-Path "$work\k.reg") { foreach ($l in [IO.File]::ReadAllLines("$work\k.reg")) { if ($l.StartsWith('[')) { $path = $l; $all[$path] = '' } elseif ($l -match '^("(?:[^"\\]|\\.)*"|@)=(.*)$') { $all["$path $($Matches[1])"] = $Matches[2] } }; Remove-Item "$work\k.reg" }
    }
    foreach ($s in 'DiagTrack', 'dmwappushservice', 'MapsBroker', 'TrkWks', 'RemoteRegistry', 'RetailDemo', 'WMPNetworkSvc', 'Fax', 'Spooler', 'WSearch', 'XblGameSave') {
        $c = Get-CimInstance Win32_Service -Filter "Name='$s'"; # The mark "delayed" is read where it is stored: what WMI tells is a copy in memory, renewed when Windows starts.
        $all["service $s"] = "$($c.StartMode) delayed=$((Get-ItemProperty "HKLM:\SYSTEM\CurrentControlSet\Services\$s" -ErrorAction SilentlyContinue).DelayedAutostart) $($c.State)"
    }
    $all['power plan'] = "$(powercfg.exe /getactivescheme)"; $all['power plans'] = (powercfg.exe /list | Sort-Object) -join '|'; $all['hibernation'] = "$(Test-Path C:\hiberfil.sys)"
    $all
}
# The server comes with some of it switched off already; then there would be nothing to try.
foreach ($c in 'DiagTrack start= auto', 'MapsBroker start= delayed-auto', 'WSearch start= delayed-auto', 'XblGameSave start= demand') { sc.exe config ($c -split ' ')[0] start= ($c -split ' ')[2] | Out-Null }
reg.exe delete 'HKLM\SOFTWARE\Policies\Microsoft\Windows\DataCollection' /v AllowTelemetry /f 2>&1 | Out-Null
reg.exe add 'HKCU\Control Panel\Desktop\WindowMetrics' /v MinAnimate /t REG_SZ /d 1 /f | Out-Null
powercfg.exe /setactive 381b4222-f694-41f0-9685-ff5bb260df2e; "power plan: $(powercfg.exe /getactivescheme)"; Get-Printer -ErrorAction SilentlyContinue | Out-Null
# What Windows itself changes all the time is found by looking twice while nothing is done.
$first = Look; Start-Sleep 45; $second = Look
$noise = @{}; foreach ($k in @($first.Keys) + @($second.Keys)) { if ("$($first[$k])" -ne "$($second[$k])" -or $first.ContainsKey($k) -ne $second.ContainsKey($k)) { $noise[$k] = 1 } }; "changes by itself: $($noise.Count)"
# An ordinary Windows writes somewhere all the time, and no list of such places is ever complete. What counts are the places the
# settings write to, taken from their own code, and everything outside of the registry of programs; the rest is only shown.
$ours = @(foreach ($file in Get-ChildItem "$PSScriptRoot\..\..\src\Volt.Windows\Optimization\*.cs") {
    $code = [IO.File]::ReadAllText($file.FullName); $short = @{}
    foreach ($m in [regex]::Matches($code, 'const string (\w+) = @?"([^"]+)"')) { $short[$m.Groups[1].Value] = $m.Groups[2].Value }
    foreach ($m in [regex]::Matches($code, '(const string (\w+) = )?\$?@?\$?"([^"\r\n]*\\[^"\r\n]*)"')) {
        # The beginning that several paths share is no place of its own.
        if ($m.Groups[2].Success -and $code.Contains("{$($m.Groups[2].Value)}\")) { continue }
        $path = [regex]::Replace($m.Groups[3].Value, '\{(\w+)\}', { param($x) if ($short.ContainsKey($x.Groups[1].Value)) { $short[$x.Groups[1].Value] } else { $x.Value } }).TrimEnd('\')
        if ($path -match '^(Software|System|Control Panel)\\' -and $path -notmatch '[{}]') { $path }
    }
}) | Sort-Object -Unique
"places the settings write to: $($ours.Count)"; $ours | ForEach-Object { "     $_" }; if ($ours.Count -lt 15) { 'WRONG: the places could not be read from the code' }
function Counts($k) {
    if (-not $k.StartsWith('[') -or $k -match '\\Control Panel') { return $true }
    # The setting writes into this key itself; below it Windows keeps the advertisements it has fetched.
    if ($k -match '\\ContentDeliveryManager\\') { return $false }
    foreach ($o in $ours) { if ($k.IndexOf("\$o]", [StringComparison]::OrdinalIgnoreCase) -ge 0 -or $k.IndexOf("\$o\", [StringComparison]::OrdinalIgnoreCase) -ge 0) { return $true } }
    $false
}
function Compare-With($before, $title) {
    $now = Look; $n = 0; $other = 0
    foreach ($k in (@($before.Keys) + @($now.Keys) | Sort-Object -Unique)) {
        if ($noise.ContainsKey($k)) { continue }
        if ($before.ContainsKey($k) -ne $now.ContainsKey($k) -or "$($before[$k])" -ne "$($now[$k])") { if (-not (Counts $k)) { $other++; if ($other -le 8) { "     not ours after $title`: $k".Substring(0, [Math]::Min(200, "     not ours after $title`: $k".Length)) }; continue }; $n++; if ($n -le 25) { "DIFFERENT after $title`: $k WAS $(if ($before.ContainsKey($k)) { $before[$k] } else { '(missing)' }) IS $(if ($now.ContainsKey($k)) { $now[$k] } else { '(missing)' })" } }
    }
    "${title}: $n differences in $($now.Count) values"
}
& $exe one "$work\j1.json" 2>&1 | ForEach-Object { "$_" }; Start-Sleep 5; Compare-With $second 'each one undone'
& $exe odd "$work\j3.json" 2>&1 | ForEach-Object { "$_" }; & $exe policy "$work\j4.json" 2>&1 | ForEach-Object { "$_" }; Start-Sleep 5; Compare-With $second 'odd values and policies undone'
& $exe all "$work\j2.json" 2>&1 | ForEach-Object { "$_" }; Start-Sleep 5; Compare-With $second 'all applied (differences expected)' | Select-Object -Last 1
& $exe undo "$work\j2.json" 2>&1 | ForEach-Object { "$_" }; Start-Sleep 5; Compare-With $second 'all undone'
if ($Older) {
    Copy-Item $work "$work-older" -Recurse; Remove-Item "$work-older\bin", "$work-older\obj" -Recurse -Force -ErrorAction SilentlyContinue
    (Get-Content "$work-older\t.csproj" -Raw).Replace($Library, $Older) | Set-Content "$work-older\t.csproj"
    $b = dotnet build "$work-older\t.csproj" -c Release -v q --nologo 2>&1; if ($LASTEXITCODE) { $b | Select-String ' error ' | Select-Object -Unique -First 6 | ForEach-Object Line; exit 1 }
    $old = (Get-ChildItem "$work-older\bin" -Recurse -Filter t.exe | Select-Object -First 1).FullName
    & $old all "$work\j5.json" 2>&1 | ForEach-Object { "$_" }; & $exe undo "$work\j5.json" 2>&1 | ForEach-Object { "$_" }; Start-Sleep 5; Compare-With $second 'applied by the older version, undone by this one'
    & $exe all "$work\j6.json" 2>&1 | Select-Object -Last 1; & $old undo "$work\j6.json" 2>&1 | Select-Object -Last 1; Start-Sleep 5; Compare-With $second 'applied by this version, undone by the older one'
}
