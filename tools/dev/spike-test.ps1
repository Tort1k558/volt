# Rows of PresentMon around long frames whose cause is known. Needs administrator rights. Shows no window; light load.
param([Parameter(Mandatory)][string]$PresentMon, [int]$Seconds = 16, [string]$Modes = 'gpu,cpu,sleep', [string]$Work = "$env:TEMP\volt-spike", [string]$Log = "$env:TEMP\volt-spike.log")
. "$PSScriptRoot\quiet.ps1"
$here = "$PSScriptRoot\fakegame"; Remove-Item $Work, $Log -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory $Work -Force | Out-Null
Copy-Item "$here\spike.cs.txt" "$Work\Program.cs"; (Get-Content "$here\game.csproj.txt" -Raw).Replace('voltfakegame', 'voltspikegame') | Set-Content "$Work\spike.csproj" -Encoding utf8
$b = dotnet build "$Work\spike.csproj" -c Release -v q --nologo 2>&1; if ($LASTEXITCODE) { $b | Select-String 'error' | Select-Object -First 4 | Out-String | Set-Content $Log; exit 1 }
$exe = (Get-ChildItem "$Work\bin" -Recurse -Filter voltspikegame.exe | Select-Object -First 1).FullName; $inv = [cultureinfo]::InvariantCulture
foreach ($mode in $Modes.Split(',')) {
    $g = Start-Process $exe -ArgumentList $Seconds, "$Work\$mode.txt", $mode -PassThru -WindowStyle Hidden; Start-Sleep 2
    $p = Start-Process $PresentMon -ArgumentList '--output_file', "$Work\$mode.csv", '--no_console_stats', '--stop_existing_session', '--session_name', "VoltSpike_$mode", '--v2_metrics', '--qpc_time_ms', '--no_track_input', '--process_id', $g.Id, '--terminate_on_proc_exit' -PassThru -WindowStyle Hidden -RedirectStandardError "$Work\$mode.err" -RedirectStandardOutput "$Work\$mode.out"
    $g.WaitForExit(); $null = $p.WaitForExit(8000); if (-not $p.HasExited) { $p.Kill() }
    $null = & logman.exe stop "VoltSpike_$mode" -ets 2>&1 # a session left behind takes the frames away from every later one
    $rows = @(Import-Csv "$Work\$mode.csv"); $timeCol = @($rows[0].PSObject.Properties.Name | Where-Object { $_ -like 'CPUStart*' })[0]
    "== $mode`: $($rows.Count) frames, $(@(Get-Content "$Work\$mode.txt").Count) planned long frames; exit $($p.ExitCode) $((Get-Content "$Work\$mode.err", "$Work\$mode.out" -ErrorAction SilentlyContinue | Select-Object -First 4) -join ' / ')" | Add-Content $Log -Encoding utf8
    $shown = 0
    foreach ($at in Get-Content "$Work\$mode.txt") {
        $t = [double]::Parse($at, $inv); $i = 0; while ($i -lt $rows.Count -and [double]::Parse($rows[$i].$timeCol, $inv) -lt $t - 12) { $i++ }
        if ($i -ge $rows.Count - 7 -or $i -eq 0) { continue }
        if ($shown++ -ge 3) { break }
        "  " + (($rows[$i..($i + 6)] | ForEach-Object { "$($_.FrameTime)|cpu $($_.CPUBusy)|wait $($_.CPUWait)|gpu $($_.GPUBusy)|lat $($_.GPULatency)" }) -join '   ') | Add-Content $Log -Encoding utf8
    }
}
Remove-Item $Work -Recurse -Force -ErrorAction SilentlyContinue
