# Applies every setting of "Windows settings" and undoes it, and compares the registry, the services and the power plans with a copy made before.
# What Volt says about itself is no proof. Changes Windows, so it runs on the servers of GitHub only. Ends with "0 wrong".
param([Parameter(Mandatory)][string]$Cli)
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This changes Windows and runs on the servers of GitHub only.' }
$ErrorActionPreference = 'Continue'
$keys = 'HKCU\Control Panel', 'HKCU\Software\Microsoft\Windows', 'HKCU\Software\Microsoft\DirectX', 'HKCU\Software\Microsoft\GameBar', 'HKCU\Software\Policies', 'HKCU\Software\Classes\CLSID', 'HKCU\System', 'HKLM\SOFTWARE\Policies', 'HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion', 'HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia', 'HKLM\SOFTWARE\Microsoft\PolicyManager\default', 'HKLM\SOFTWARE\Microsoft\Windows Defender', 'HKLM\SYSTEM\CurrentControlSet\Control', 'HKLM\SYSTEM\CurrentControlSet\Services'
function Take($name) {
    New-Item -ItemType Directory "C:\t\$name" -Force | Out-Null; $all = @{}; $i = 0
    foreach ($k in $keys) {
        $f = "C:\t\$name\$($i++).reg"; reg export $k $f /y 2>$null | Out-Null; if (-not (Test-Path $f)) { continue }
        $path = ''; $value = ''; foreach ($l in [IO.File]::ReadLines($f)) {
            if ($value) { $value += $l.Trim(); if ($l.EndsWith('\')) { $value = $value.TrimEnd('\'); continue }; $all["$path|$(($value -split '=', 2)[0])"] = ($value -split '=', 2)[1]; $value = ''; continue }
            if ($l.StartsWith('[')) { $path = $l; $all["$path|"] = 'key' } elseif ($l.EndsWith('\') -and $l -match '=hex') { $value = $l.TrimEnd('\') } elseif ($l -match '=') { $p = $l -split '=', 2; $all["$path|$($p[0])"] = $p[1] }
        }
    }
    Get-Service | ForEach-Object { $all["service|$($_.Name)"] = "$($_.StartType)" }
    $all['power|plans'] = ((powercfg /list) -join ' '); $all['power|sleep'] = "$((Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Power').HibernateEnabled)"; $all
}
function Compare-All($a, $b) { $d = @{}; foreach ($k in $b.Keys) { if (-not $a.ContainsKey($k)) { $d[$k] = "new: $($b[$k])" } elseif ($a[$k] -cne $b[$k]) { $d[$k] = "$($a[$k]) -> $($b[$k])" } }; foreach ($k in $a.Keys) { if (-not $b.ContainsKey($k)) { $d[$k] = "gone: $($a[$k])" } }; $d }
# Windows itself writes all the time: what changes without Volt does not count.
$first = Take a; Start-Sleep 45; $before = Take b; $noise = Compare-All $first $before
& $Cli tweaks-all C:\t\log.txt 2>&1 | Out-Null; $log = @(Get-Content C:\t\log.txt -Encoding UTF8); $log
$after = Take c; $left = Compare-All $before $after; $wrong = 0; $own = 0
# Written by Windows in answer to a change or by the clock: colours after a broadcast, open windows, advertising, warnings, virus definitions.
$windows = 'SystemProtectedUserData|\\SessionInfo\\|IrisService|Security and Maintenance\\Checks|Windows Defender\\(Signature|Diagnostics|Scan|Quarantine|Reporting|CoreService|Spynet)|CloudStore|ContentDeliveryManager\\(Health|Creative)|\\Notifications\\|\\DeliveryOptimization|\\WindowsUpdate\\|UserAssist|\\Search\\|AppReadiness|\\Installer\\|LastLoggedOn|\\Diagnostics\\|\\SharedAccess\\Epoch|\\bam\\|\\Tcpip\\Parameters\\Interfaces|\\W32Time\\|\\Dhcp|\\Winlogon|\\Fcon\]|\\hivelist\]|\\WMI\\Security\]'
foreach ($k in $left.Keys | Sort-Object) { if ($noise.ContainsKey($k) -or $k -match $windows) { $own++; continue }; $wrong++; "LEFT $k  $($left[$k])".Substring(0, [Math]::Min(330, "LEFT $k  $($left[$k])".Length)) }
"$($left.Count) places differ, $own of them are the business of Windows; $($noise.Count) moved without Volt"
$bad = @($log | Where-Object { $_ -match '^BAD' }).Count; "$($bad + $wrong) wrong"