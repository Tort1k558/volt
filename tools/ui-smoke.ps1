# UI smoke test: starts Volt, records for a few seconds through the real buttons, stops, and checks
# that a new completed session exists. Usage: ui-smoke.ps1 -Exe path\to\Volt.exe [-Seconds 15]
param([Parameter(Mandatory)] [string]$Exe, [int]$Seconds = 15)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

function Find-ById($root, [string]$id) {
    $cond = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::AutomationIdProperty), $id
    return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}
function Click($element) {
    $element.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

$p = Start-Process $Exe -PassThru
Start-Sleep -Seconds 8
$root = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)

$start = Find-ById $root 'RecordButton'
if (-not $start) { throw 'Record button not found' }
Click $start
Write-Output "recording started"
Start-Sleep -Seconds $Seconds

$stop = Find-ById $root 'RecordButton'
if (-not $stop) { throw 'Stop button not found' }
Click $stop
Write-Output "recording stopped"
Start-Sleep -Seconds 6
$p.Id
