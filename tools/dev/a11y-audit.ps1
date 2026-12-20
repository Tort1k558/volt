# Accessibility audit: opens every page and lists visible buttons, check boxes, combo boxes, edits, sliders and radio
# buttons that have no UI Automation name (screen readers would announce nothing). Scroll-bar repeat buttons are
# standard WPF parts and are ignored.
# Usage: powershell -File tools\dev\a11y-audit.ps1 [-Exe path\Volt.exe]
param([string]$Exe = "$env:TEMP\volt-dev\Volt.exe")
$env:VOLT_NO_ELEVATE = "1"  # tests drive the window of the process they start
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$AE = [System.Windows.Automation.AutomationElement]; $TS = [System.Windows.Automation.TreeScope]; $CT = [System.Windows.Automation.ControlType]
function Items($root) { $root.FindAll($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition $AE::ControlTypeProperty, $CT::ListItem)) }
$p = Start-Process $Exe -PassThru; Start-Sleep 10
$root = $AE::FromHandle($p.MainWindowHandle)
$pages = Items $root | Where-Object { $_.Current.Name } | ForEach-Object { $_.Current.Name } | Select-Object -Unique
$problems = 0
foreach ($n in $pages) {
  $item = Items $root | Where-Object { $_.Current.Name -eq $n } | Select-Object -First 1
  try { $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() } catch { continue }
  Start-Sleep 3
  foreach ($type in $CT::Button, $CT::CheckBox, $CT::ComboBox, $CT::Edit, $CT::Slider, $CT::RadioButton) {
    $root.FindAll($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition $AE::ControlTypeProperty, $type)) |
      Where-Object { -not $_.Current.Name -and -not $_.Current.IsOffscreen -and $_.Current.ClassName -ne 'RepeatButton' } |
      ForEach-Object { $problems++; "$n | $($type.ProgrammaticName) | id=$($_.Current.AutomationId) | class=$($_.Current.ClassName)" }
  }
}
$p.CloseMainWindow() | Out-Null; $p.WaitForExit(15000) | Out-Null
"pages checked: $($pages.Count); unnamed controls: $problems"
exit [int]($problems -gt 0)
