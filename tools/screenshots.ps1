# Captures README screenshots from a portable copy of Volt (its data stays in .\data next to the exe).
# Usage: screenshots.ps1 -Exe <path to portable Volt.exe> -OutDir docs\screenshots [-Lang en]
param([Parameter(Mandatory)] [string]$Exe, [string]$OutDir = "docs\screenshots", [string]$Lang = "en", [switch]$Benchmark, [string[]]$Only = @())
$ErrorActionPreference = 'Stop'
$shot = Join-Path $PSScriptRoot 'shot.ps1'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
New-Item -ItemType Directory -Force $OutDir | Out-Null

function Capture([string]$page, [string]$name, [int]$wait = 9, [int]$selectItem = -1) {
    if ($Only.Count -gt 0 -and $page -notin $Only) { return }
    $p = Start-Process $Exe -ArgumentList "--lang=$Lang --page=$page" -PassThru
    Start-Sleep -Seconds $wait
    if ($selectItem -ge 0) {
        # Selects a list item through UI Automation, e.g. the session that has events.
        $root = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
        $cond = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::ControlTypeProperty), ([System.Windows.Automation.ControlType]::ListItem)
        $items = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
        $sessionItems = @($items | Where-Object { $_.Current.Name -match 'Demo|Демо' })
        if ($sessionItems.Count -gt $selectItem) {
            $sessionItems[$selectItem].GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
            Start-Sleep -Seconds 3
        }
    }
    & powershell -ExecutionPolicy Bypass -File $shot -Out (Join-Path $OutDir "$name.png") -ProcessId $p.Id -Width 1400 -Height 900
    Stop-Process -Id $p.Id -Force
    Start-Sleep -Seconds 1
}

Capture 'overview' "overview-$Lang" 14
Capture 'sessions' "sessions-$Lang" 9 1
Capture 'compare' "compare-$Lang"
Capture 'sensors' "sensors-$Lang" 12
Capture 'system' "system-$Lang" 12
Capture 'drivers' "drivers-$Lang" 12
Capture 'stress' "stress-$Lang"

if ($Benchmark) {
    $p = Start-Process $Exe -ArgumentList "--lang=$Lang --page=benchmark" -PassThru
    Start-Sleep -Seconds 8
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
    $cond = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::AutomationIdProperty), 'RunBenchmark'
    $button = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
    $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Seconds 150
    & powershell -ExecutionPolicy Bypass -File $shot -Out (Join-Path $OutDir "benchmark-$Lang.png") -ProcessId $p.Id -Width 1400 -Height 900
    Stop-Process -Id $p.Id -Force
}
