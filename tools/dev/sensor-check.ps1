# Compares the sensors of Volt with what Windows says by other ways, over the same time. Needs administrator rights.
param([Parameter(Mandatory)][string]$Cli, [int]$Seconds = 40, [string]$Log = "$env:TEMP\volt-sensorcheck.log")
$csv = "$env:TEMP\volt-sc.csv"; Remove-Item $csv -Force -ErrorAction SilentlyContinue
$p = Start-Process $Cli -ArgumentList 'record', '--seconds', $Seconds, '--out', "`"$csv`"" -PassThru -WindowStyle Hidden
Start-Sleep 6
$rows = @()
while (-not $p.HasExited) {
    $cpu = Get-CimInstance Win32_PerfFormattedData_Counters_ProcessorInformation -Filter "Name='_Total'"
    $os = Get-CimInstance Win32_OperatingSystem; $mem = Get-CimInstance Win32_PerfFormattedData_PerfOS_Memory
    $gpu = Get-CimInstance Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine
    $byEngine = $gpu | Group-Object { $_.Name -replace '^pid_\d+_', '' } | ForEach-Object { ($_.Group | Measure-Object UtilizationPercentage -Sum).Sum }
    $vram = (Get-CimInstance Win32_PerfFormattedData_GPUPerformanceCounters_GPUAdapterMemory | Measure-Object DedicatedUsage -Maximum).Maximum / 1MB
    $rows += [pscustomobject]@{ Load = $cpu.PercentProcessorTime; Mhz = $cpu.ProcessorFrequency * $cpu.PercentProcessorPerformance / 100; Free = $os.FreePhysicalMemory / 1KB; Total = $os.TotalVisibleMemorySize / 1KB
        Commit = $mem.CommittedBytes / 1MB; Limit = $mem.CommitLimit / 1MB; Gpu = ($byEngine | Measure-Object -Maximum).Maximum; Vram = $vram }
    Start-Sleep -Milliseconds 300
}
$out = @("samples of Windows: $($rows.Count)")
foreach ($n in 'Load', 'Mhz', 'Free', 'Total', 'Commit', 'Limit', 'Gpu', 'Vram') { $m = $rows | Measure-Object $n -Average -Minimum -Maximum; $out += "windows ${n}: mean {0:0.0} ({1:0.0}..{2:0.0})" -f $m.Average, $m.Minimum, $m.Maximum }
Get-PhysicalDisk | ForEach-Object { $r = $_ | Get-StorageReliabilityCounter; $out += "windows disk $($_.FriendlyName): $($r.Temperature) C, wear $($r.Wear), hours $($r.PowerOnHours)" }
$out | Set-Content $Log -Encoding utf8
