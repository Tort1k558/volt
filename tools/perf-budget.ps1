# Measures Volt's own resource use while recording with the Overview page open.
# Usage: perf-budget.ps1 -Exe <Volt.exe> [-WarmupSeconds 600] [-MeasureSeconds 600]
# The exe should be a portable copy (portable.txt next to it) so the test data stays separate.
param([Parameter(Mandatory)] [string]$Exe, [int]$WarmupSeconds = 600, [int]$MeasureSeconds = 600)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

$p = Start-Process $Exe -ArgumentList '--page=overview' -PassThru
Start-Sleep -Seconds 10
$root = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
$cond = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::AutomationIdProperty), 'RecordButton'
$button = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
$button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
"recording started at $(Get-Date -Format T)"

Start-Sleep -Seconds $WarmupSeconds
$p.Refresh()
$cpu0 = $p.TotalProcessorTime
$t0 = Get-Date
$ws = New-Object System.Collections.Generic.List[double]
while (((Get-Date) - $t0).TotalSeconds -lt $MeasureSeconds) {
    Start-Sleep -Seconds 5
    $p.Refresh()
    $ws.Add($p.WorkingSet64 / 1MB)
}
$p.Refresh()
$elapsed = ((Get-Date) - $t0).TotalSeconds
$cpuShare = ($p.TotalProcessorTime - $cpu0).TotalSeconds / $elapsed / [Environment]::ProcessorCount * 100
"warmup_s=$WarmupSeconds measure_s=$([int]$elapsed)"
"cpu_percent_of_machine={0:N2}" -f $cpuShare
"working_set_avg_mb={0:N0} max_mb={1:N0}" -f ($ws | Measure-Object -Average).Average, ($ws | Measure-Object -Maximum).Maximum
try {
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
    $button = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
    $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Seconds 10
    "recording stopped"
} catch { "could not stop recording through the UI: $($_.Exception.Message)" }
Stop-Process -Id $p.Id -Force
