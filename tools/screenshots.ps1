# Captures README screenshots from a portable copy of Volt (its data stays in .\data next to the exe).
# Usage: screenshots.ps1 -Exe <path to portable Volt.exe> -OutDir docs\screenshots [-Lang en]
param([Parameter(Mandatory)] [string]$Exe, [string]$OutDir = "docs\screenshots", [string]$Lang = "en", [switch]$Benchmark, [string[]]$Only = @())
$env:VOLT_NO_ELEVATE = "1"  # tests drive the window of the process they start
$ErrorActionPreference = 'Stop'
$Only = @($Only | ForEach-Object { $_ -split ',' } | Where-Object { $_ })
$shot = Join-Path $PSScriptRoot 'shot.ps1'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
New-Item -ItemType Directory -Force $OutDir | Out-Null

# Closing the window normally keeps the rolling background recording from being kept as a "crash" session.
function Close-Volt($proc) { $proc.CloseMainWindow() | Out-Null; if (-not $proc.WaitForExit(15000)) { Stop-Process -Id $proc.Id -Force } }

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
    Close-Volt $p
    Start-Sleep -Seconds 1
}

Capture 'overview' "overview-$Lang" 14
Capture 'sessions' "sessions-$Lang" 9 1
Capture 'compare' "compare-$Lang"
Capture 'sensors' "sensors-$Lang" 12
Capture 'system' "system-$Lang" 12
Capture 'drivers' "drivers-$Lang" 12
Capture 'stress' "stress-$Lang"
Capture 'health' "health-$Lang" 14
Capture 'games' "games-$Lang" 12
Capture 'optimization' "optimization-$Lang" 14
Capture 'cleaner' "cleaner-$Lang" 14
Capture 'crashes' "crashes-$Lang" 12
Capture 'disks' "disks-$Lang" 12

function RunAndCapture([string]$page, [string]$automationId, [int]$seconds, [string]$name) {
    if ($Only.Count -gt 0 -and $page -notin $Only) { return }
    $p = Start-Process $Exe -ArgumentList "--lang=$Lang --page=$page" -PassThru
    Start-Sleep -Seconds 8
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
    $cond = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::AutomationIdProperty), $automationId
    $button = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
    $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Seconds $seconds
    & powershell -ExecutionPolicy Bypass -File $shot -Out (Join-Path $OutDir "$name.png") -ProcessId $p.Id -Width 1400 -Height 900
    Close-Volt $p
    Start-Sleep -Seconds 1
}

if ($Benchmark) { RunAndCapture 'latency' 'RunLatency' 25 "latency-$Lang" }

if ($Benchmark -and ($Only.Count -eq 0 -or 'benchmark' -in $Only)) {
    $p = Start-Process $Exe -ArgumentList "--lang=$Lang --page=benchmark" -PassThru
    Start-Sleep -Seconds 8
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
    $cond = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::AutomationIdProperty), 'RunBenchmark'
    $button = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
    $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Seconds 260
    & powershell -ExecutionPolicy Bypass -File $shot -Out (Join-Path $OutDir "benchmark-$Lang.png") -ProcessId $p.Id -Width 1400 -Height 900
    Close-Volt $p
}
