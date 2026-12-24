# What PresentMon reports for a game with a frame-rate cap of its own and for one limited by the processor.
# Needs administrator rights. Shows no window; uses one processor thread for a few seconds.
param([Parameter(Mandatory)][string]$PresentMon, [int]$Seconds = 12, [string]$Work = "$env:TEMP\volt-captest", [string]$Log = "$env:TEMP\volt-captest.log")
. "$PSScriptRoot\quiet.ps1"
$here = "$PSScriptRoot\fakegame"; Remove-Item $Work, $Log -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory $Work -Force | Out-Null
Copy-Item "$here\cap.cs.txt" "$Work\Program.cs"; (Get-Content "$here\game.csproj.txt" -Raw).Replace('voltfakegame', 'voltcapgame') | Set-Content "$Work\cap.csproj" -Encoding utf8
$b = dotnet build "$Work\cap.csproj" -c Release -v q --nologo 2>&1; if ($LASTEXITCODE) { $b | Select-String 'error' | Select-Object -First 4 | Out-String | Set-Content $Log; exit 1 }
$exe = (Get-ChildItem "$Work\bin" -Recurse -Filter voltcapgame.exe | Select-Object -First 1).FullName
foreach ($mode in 'sleep', 'spin', 'cpu') {
    $g = Start-Process $exe -ArgumentList $Seconds, "$Work\$mode.txt", $mode -PassThru -WindowStyle Hidden; Start-Sleep 2
    $p = Start-Process $PresentMon -ArgumentList '--output_file', "$Work\$mode.csv", '--no_console_stats', '--stop_existing_session', '--session_name', 'VoltCapTest', '--v2_metrics', '--qpc_time_ms', '--no_track_input', '--process_id', $g.Id, '--timed', ($Seconds - 5), '--terminate_after_timed' -PassThru -WindowStyle Hidden
    $null = $p.WaitForExit(($Seconds + 10) * 1000); if (-not $p.HasExited) { $p.Kill() }; $g.WaitForExit()
    $rows = Import-Csv "$Work\$mode.csv"; $inv = [cultureinfo]::InvariantCulture
    $num = { param($name) $rows | ForEach-Object { $x = 0.0; if ([double]::TryParse($_.$name, 'Float', $inv, [ref]$x)) { $x } } }
    $frame = @(& $num 'FrameTime' | Sort-Object); $cpu = @(& $num 'CPUBusy'); $wait = @(& $num 'CPUWait'); $gpu = @(& $num 'GPUBusy'); $m = $frame[$frame.Count / 2]
    $near = @($frame | Where-Object { [Math]::Abs($_ - $m) -le $m * 0.04 }).Count / $frame.Count
    "$mode`: $($frame.Count) frames; frame $([Math]::Round($m, 1)) ms, CPUBusy $([Math]::Round(($cpu | Measure-Object -Average).Average, 1)), CPUWait $([Math]::Round(($wait | Measure-Object -Average).Average, 1)), GPUBusy $([Math]::Round(($gpu | Measure-Object -Average).Average, 2)); within 4 % of the median: $([Math]::Round($near * 100)) %; $(Get-Content "$Work\$mode.txt")" | Add-Content $Log -Encoding utf8
}
Remove-Item $Work -Recurse -Force -ErrorAction SilentlyContinue
