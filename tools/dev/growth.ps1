# Does Volt grow while it stays in the tray? Needs administrator rights (all sensors, as most users run it).
# One line a minute. -PeriodMs below 1000 does nothing: Volt never polls more often than once a second.
param([Parameter(Mandatory)][string]$Volt, [int]$Minutes = 40, [int]$PeriodMs = 250, [string]$Log = "$env:TEMP\volt-growth.log")
. "$PSScriptRoot\quiet.ps1"
$work = "$env:TEMP\volt-growth"; Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue; Remove-Item $Log -ErrorAction SilentlyContinue
Copy-Item $Volt $work -Recurse; Set-Content "$work\portable.txt" ''; New-Item -ItemType Directory "$work\data" -Force | Out-Null
[IO.File]::WriteAllText("$work\data\settings.json", "{`"PeriodMs`":$PeriodMs,`"CheckUpdates`":false,`"AlwaysAdmin`":false,`"AutoRecordGames`":false,`"AutoRecordIntroduced`":true,`"WelcomeDismissed`":true}")
$env:VOLT_NO_ELEVATE = '1'; $env:VOLT_START_MINIMIZED = '1'
$p = Start-Process "$work\Volt.exe" -PassThru -WindowStyle Hidden; $null = $p.Handle
'minute private set handles threads cpu db_KB wal_KB' | Set-Content $Log -Encoding utf8
# .NET lets more or less rubbish pile up depending on the cache: without this an odd result could not be explained.
Get-CimInstance Win32_Processor | Select-Object -First 1 | ForEach-Object { "processor $($_.Name.Trim()), $($_.NumberOfLogicalProcessors) threads, L3 $($_.L3CacheSize) KB" } | Add-Content $Log
for ($m = 1; $m -le $Minutes -and -not $p.HasExited; $m++) {
    Start-Sleep 60; $p.Refresh(); if ($p.HasExited) { "ENDED with code $($p.ExitCode)" | Add-Content $Log; break }
    $db = (Get-Item "$work\data\volt.db" -ErrorAction SilentlyContinue).Length; $wal = (Get-ChildItem "$work\data" -Filter '*.log' -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum
    "$m $([Math]::Round($p.PrivateMemorySize64 / 1MB, 1)) $([int]($p.WorkingSet64 / 1MB)) $($p.HandleCount) $($p.Threads.Count) $([Math]::Round($p.TotalProcessorTime.TotalSeconds, 1)) $([int]($db / 1KB)) $([int]($wal / 1KB))" | Add-Content $Log
}
if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force }; Start-Sleep 2; Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue; 'done' | Add-Content $Log
