# What does Volt itself cost while it waits in the tray? Needs administrator rights (all sensors, as most users run it).
# Starts a portable copy minimised, lets it settle and then watches processor time, memory, drive writes and handles.
param([Parameter(Mandatory)][string]$Volt, [int]$Settle = 60, [int]$Minutes = 4, [string]$Log = "$env:TEMP\volt-footprint.log")
. "$PSScriptRoot\quiet.ps1"
$work = "$env:TEMP\volt-footprint"; Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
Copy-Item $Volt $work -Recurse; Set-Content "$work\portable.txt" ''; New-Item -ItemType Directory "$work\data" -Force | Out-Null
[IO.File]::WriteAllText("$work\data\settings.json", '{"CheckUpdates":false,"AlwaysAdmin":false,"AutoRecordGames":false,"AutoRecordIntroduced":true,"WelcomeDismissed":true}')
$env:VOLT_NO_ELEVATE = '1'; $env:VOLT_START_MINIMIZED = '1'; $cores = [Environment]::ProcessorCount; $lines = @()
$p = Start-Process "$work\Volt.exe" -PassThru -WindowStyle Hidden; $null = $p.Handle # keeps the exit code readable
function Family { @($p.Id) + @(Get-CimInstance Win32_Process -Filter "ParentProcessId=$($p.Id)" | ForEach-Object ProcessId) }
function Look {
    $all = @(Family | ForEach-Object { Get-CimInstance Win32_Process -Filter "ProcessId=$_" }); $own = $all | Where-Object ProcessId -eq $p.Id; $q = Get-Process -Id $p.Id
    [pscustomobject]@{ At = [DateTime]::UtcNow; Cpu = ($all | ForEach-Object { ($_.KernelModeTime + $_.UserModeTime) / 1e7 } | Measure-Object -Sum).Sum; OwnCpu = ($own.KernelModeTime + $own.UserModeTime) / 1e7
        Private = $q.PrivateMemorySize64 / 1MB; Set = $q.WorkingSet64 / 1MB; Write = $own.WriteTransferCount / 1MB; Handles = $q.HandleCount; Threads = $q.Threads.Count; Others = $all.Count - 1 }
}
Start-Sleep $Settle; $a = Look; $lines += "start and first $Settle s: $([Math]::Round($a.Cpu, 1)) s of processor time, peak memory $([int]((Get-Process -Id $p.Id).PeakWorkingSet64 / 1MB)) MB"
$first = $a
for ($m = 1; $m -le $Minutes; $m++) {
    Start-Sleep 60; if ($p.HasExited) { $lines += "VOLT ENDED at $($p.ExitTime.ToString('HH:mm:ss')) with code $($p.ExitCode)"; break }; $b = Look; $s = ($b.At - $a.At).TotalSeconds
    $lines += "minute $m`: processor {0:0.00} % (Volt alone {1:0.00} %), private {2:0} MB, working set {3:0} MB, writes {4:0} KB/s, handles {5}, threads {6}, helpers {7}" -f (100 * ($b.Cpu - $a.Cpu) / $s / $cores), (100 * ($b.OwnCpu - $a.OwnCpu) / $s / $cores), $b.Private, $b.Set, (1024 * ($b.Write - $a.Write) / $s), $b.Handles, $b.Threads, $b.Others
    $a = $b
}
if (-not $p.HasExited) { Family | ForEach-Object { Stop-Process -Id $_ -Force -ErrorAction SilentlyContinue } }; Start-Sleep 2
$lines | Set-Content $Log -Encoding utf8; Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
