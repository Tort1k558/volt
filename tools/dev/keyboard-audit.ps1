# Keyboard and screen reader audit with real keys, for servers only: it opens a window and takes the keyboard.
# Every page is walked through with Tab. Wrong are: a focus nobody can see, a trap, a focus on something screen readers do not know,
# a Tab key that opens tabs or has to be pressed a hundred times, a control without a name, a row that is called like a class of the program, an icon read aloud as a letter,
# and a search that does not give the focus back.
# Usage: powershell -File tools\dev\keyboard-audit.ps1 -Exe path\Volt.exe [-Lang ru] [-Out folder]
param([Parameter(Mandatory)][string]$Exe, [string]$Lang = 'en', [string]$Out = "$env:TEMP\volt-keys", [int]$Most = 100, [string]$More = '')
if (-not $env:CI) { 'This script takes the keyboard and belongs on a server (CI=true).'; exit 2 }
$env:VOLT_NO_ELEVATE = '1'; New-Item -ItemType Directory $Out -Force | Out-Null
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type -ReferencedAssemblies System.Drawing @"
using System; using System.Drawing; using System.Drawing.Imaging; using System.Runtime.InteropServices;
public static class Keys2 {
  [DllImport("user32.dll")] static extern void keybd_event(byte k, byte s, uint f, UIntPtr e);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h, int x, int y, int w, int hh, bool r);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  public static void Press(params byte[] keys) { foreach (var k in keys) keybd_event(k, 0, k >= 0x21 && k <= 0x2E ? 1u : 0u, UIntPtr.Zero); for (int i = keys.Length - 1; i >= 0; i--) keybd_event(keys[i], 0, 2u | (keys[i] >= 0x21 && keys[i] <= 0x2E ? 1u : 0u), UIntPtr.Zero); }
  public static Bitmap Shot(int x, int y, int w, int h) { var b = new Bitmap(Math.Max(1, w), Math.Max(1, h), PixelFormat.Format32bppArgb); using (var g = Graphics.FromImage(b)) g.CopyFromScreen(x, y, 0, 0, b.Size); return b; }
  public static int Changed(Bitmap a, Bitmap b) { int n = 0; for (int y = 0; y < a.Height; y++) for (int x = 0; x < a.Width; x++) { var p = a.GetPixel(x, y); var q = b.GetPixel(x, y); if (Math.Abs(p.R - q.R) + Math.Abs(p.G - q.G) + Math.Abs(p.B - q.B) > 45) n++; } return n; }
}
"@
[Keys2]::SetProcessDPIAware() | Out-Null
$AE = [System.Windows.Automation.AutomationElement]; $TS = [System.Windows.Automation.TreeScope]; $CT = [System.Windows.Automation.ControlType]
$p = Start-Process $Exe -ArgumentList (@("--lang=$Lang") + @($More -split ' ' | Where-Object { $_ })) -PassThru; Start-Sleep 14; $p.Refresh()
[Keys2]::MoveWindow($p.MainWindowHandle, 20, 10, 1280, 800, $true) | Out-Null; [Keys2]::SetForegroundWindow($p.MainWindowHandle) | Out-Null; [Keys2]::SetCursorPos(1900, 1060) | Out-Null; Start-Sleep 2
$root = $AE::FromHandle($p.MainWindowHandle); $wrong = New-Object System.Collections.Generic.List[string]
"front: $([Keys2]::GetForegroundWindow() -eq $p.MainWindowHandle)"
function Now { try { $f = $AE::FocusedElement; $c = $f.Current; if ($c.ProcessId -ne $p.Id) { return $null }; $r = $c.BoundingRectangle; [pscustomobject]@{ Id = ($f.GetRuntimeId() -join '.'); Name = $c.Name; Type = $c.ControlType.ProgrammaticName -replace '^ControlType\.', ''; Class = $c.ClassName; R = $r; Off = $c.IsOffscreen; E = $f } } catch { $null } }
function Rows { $root.FindAll($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition $AE::ControlTypeProperty, $CT::ListItem)) }
function Bad($text) { if (-not $script:wrong.Contains($text)) { $script:wrong.Add($text); "KEYS WRONG $text" } }
function Whole($n) { if ([double]::IsInfinity($n) -or [double]::IsNaN($n)) { -1 } else { [int]$n } }
$pages = @(Rows | Where-Object { $_.Current.Name -and $_.Current.BoundingRectangle.X -lt 200 } | ForEach-Object { $_.Current.Name } | Select-Object -Unique); "pages: $($pages.Count)"
function Walk($page, $from) {
  $from.SetFocus(); Start-Sleep -Milliseconds 300
  $seen = @{}; $stops = 0; $before = $null; $shot = $null; $log = @(); $sameAgain = 0
  $unknown = 0; $strip = 0
  while ($stops -lt $Most) {
    [Keys2]::Press(9); Start-Sleep -Milliseconds 130; $now = Now
    if (-not $now) { Bad "$page | after '$($before.Name)' the focus is nowhere"; break }
    if ($before -and $shot) {
      $r = $null; try { $r = $before.E.Current.BoundingRectangle } catch { }
      if ($r -and $r.X -eq $before.R.X -and $r.Y -eq $before.R.Y -and $r.Width -eq $before.R.Width) { $again = [Keys2]::Shot($box[0], $box[1], $box[2], $box[3]); $n = [Keys2]::Changed($shot, $again); $again.Dispose(); if ($n -lt 12) { Bad "$page | focus not visible ($n points): $($before.Type) '$($before.Name)' $($before.Class)" } }
    }
    # The window itself is named when the focus is on something screen readers know nothing about. Several of them may follow each other.
    if ($now.Type -eq 'Window') { $unknown++; Bad "$page | after '$($before.Name)' the focus is on something unknown to screen readers"; if ($unknown -gt 12) { break }; if ($shot) { $shot.Dispose(); $shot = $null }; $stops++; continue }
    if ($now.Type -eq 'TabItem') { $strip++; if ($strip -ge 2) { Bad "$page | the Tab key goes through the tabs one by one" } } else { $strip = 0 }
    if ($before -and $now.Id -eq $before.Id) { $sameAgain++; if ($sameAgain -ge 2) { Bad "$page | trap: $($now.Type) '$($now.Name)' $($now.Class)"; break } } else { $sameAgain = 0 }
    if ($seen.ContainsKey($now.Id) -and $now.Id -ne $before.Id) { break }
    $seen[$now.Id] = 1; $stops++; $log += "$stops $($now.Type) | $($now.Name) | $($now.Class) | $(Whole $now.R.X),$(Whole $now.R.Y) $(Whole $now.R.Width)x$(Whole $now.R.Height) off=$($now.Off)"
    if (-not $now.Name) { Bad "$page | no name: $($now.Type) $($now.Class) at $(Whole $now.R.X),$(Whole $now.R.Y)" }
    if ($shot) { $shot.Dispose(); $shot = $null }
    if ($now.R.Width -gt 0 -and $now.R.Width -lt 1300 -and -not $now.Off) { $box = @([int]($now.R.X - 5), [int]($now.R.Y - 5), [int][Math]::Min(1300, $now.R.Width + 10), [int][Math]::Min(60, $now.R.Height + 10)); $shot = [Keys2]::Shot($box[0], $box[1], $box[2], $box[3]) }
    elseif ($now.Off) { Bad "$page | focus outside of what is seen: $($now.Type) '$($now.Name)'" }
    $before = $now
  }
  if ($stops -ge $Most) { Bad "$page | more than $Most times the Tab key to get through the page" }
  $log | Set-Content "$Out\$Lang-$($page -replace '\W', '_').txt" -Encoding UTF8
  "KEYS $page`: $stops stops"
}
function Names($page) {
  $all = $root.FindAll($TS::Descendants, [System.Windows.Automation.Condition]::TrueCondition); $said = @{}
  foreach ($e in $all) { try { $c = $e.Current; $n = $c.Name; $type = $c.ControlType.ProgrammaticName -replace '^ControlType\.', ''
    if ($n -match '^(Volt|System)\.[A-Z]' -or $n -match '^\w+ \{ \w+ = ') { $key = "$type like a class: $n" }
    elseif ($n -match '^\s*[\uE000-\uF8FF]\s*$' -and $type -ne 'Text') { $key = "$type read as an icon: $($c.ClassName) $($c.AutomationId)" }
    elseif (-not $n -and -not $c.IsOffscreen -and $type -match '^(Button|CheckBox|ComboBox|Edit|Slider|RadioButton|List|DataGrid|Tab|TabItem|ListItem|Hyperlink|ProgressBar)$' -and $c.ClassName -notmatch 'RepeatButton|ScrollBar|^ItemsControl$' -and $c.AutomationId -notmatch '^PART_|HeaderSite') { $key = "$type without a name: $($c.ClassName) $($c.AutomationId)" } else { continue }
    if (-not $said[$key]) { $said[$key] = 1; Bad "$page | $key" } } catch { } }
}
# The button in a cell of a table: the Tab key does not stop there, so Space on the cell has to press it.
function Cells($page) {
  $table = $root.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition $AE::ControlTypeProperty, $CT::DataGrid)); if (-not $table -or $table.Current.IsOffscreen) { return }
  $toggle = $table.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition $AE::IsTogglePatternAvailableProperty, $true)); if (-not $toggle) { return }
  $cell = [System.Windows.Automation.TreeWalker]::RawViewWalker.GetParent($toggle); $pattern = [System.Windows.Automation.TogglePattern]::Pattern
  try { $before = $toggle.GetCurrentPattern($pattern).Current.ToggleState; $cell.SetFocus(); Start-Sleep -Milliseconds 400; [Keys2]::Press(0x20); Start-Sleep -Milliseconds 700; $after = $toggle.GetCurrentPattern($pattern).Current.ToggleState } catch { "KEYS $page`: the cell could not be tried: $($_.Exception.Message)"; return }
  if ($after -eq $before) { Bad "$page | Space does not press the button in a cell: $($toggle.Current.Name)" } else { [Keys2]::Press(0x20); $script:cells++; "KEYS $page`: Space presses the button in a cell" }
}
$cells = 0
foreach ($n in $pages) {
  $item = Rows | Where-Object { $_.Current.Name -eq $n -and $_.Current.BoundingRectangle.X -lt 200 } | Select-Object -First 1
  $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 7
  $b = [Keys2]::Shot(20, 10, 1280, 800); $b.Save("$Out\$Lang-$($n -replace '\W', '_').png"); $b.Dispose()
  Names $n; Walk $n $item
  # The tabs of a section: every one is a page of its own.
  $tabs = @($root.FindAll($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition $AE::ControlTypeProperty, $CT::TabItem)) | Where-Object { -not $_.Current.IsOffscreen }) + @(Rows | Where-Object { $_.Current.BoundingRectangle.X -gt 230 -and $_.Current.BoundingRectangle.Y -lt 135 -and $_.Current.BoundingRectangle.Y -gt 60 })
  foreach ($tab in @($tabs | Select-Object -Skip 1 -First 5)) { try { $tn = "$n / $($tab.Current.Name)"; $tab.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 3; Names $tn; Walk $tn $tab; Cells $tn } catch { "KEYS $n`: a tab went away" } }
}
if (-not $cells) { Bad 'tables | no button in a cell was tried' }
# The search: Esc gives the focus back, Enter opens a page and leaves the focus in the window.
$first = Rows | Where-Object { $_.Current.Name -eq $pages[0] } | Select-Object -First 1; $first.SetFocus(); Start-Sleep 1; $was = Now
[Keys2]::Press(0x11, 0x4B); Start-Sleep 1; $in = Now; if ($in.Type -ne 'Edit') { Bad "search | Ctrl+K leads to $($in.Type) '$($in.Name)'" }
for ($i = 0; $i -lt 6; $i++) { [Keys2]::Press(9); Start-Sleep -Milliseconds 150; $at = Now; if ($at.R.X -lt 200 -or $at.R.Y -lt 60) { Bad "search | the Tab key leaves the open search: $($at.Type) '$($at.Name)'"; break } }
$in.E.SetFocus(); [Keys2]::Press(0x1B); Start-Sleep 1; $back = Now; if ($back.Id -ne $was.Id) { Bad "search | after Esc the focus is at $($back.Type) '$($back.Name)' instead of '$($was.Name)'" }
$first.SetFocus(); [Keys2]::Press(0x11, 0x4B); Start-Sleep 1; [Keys2]::Press(0x4D); [Keys2]::Press(0x28); [Keys2]::Press(0x0D); Start-Sleep 3; $after = Now
if (-not $after -or $after.Type -eq 'Window' -or $after.Off) { Bad "search | after Enter the focus is at $($after.Type) '$($after.Name)'" }
$p.Kill(); $p.WaitForExit(); "$($wrong.Count) wrong with the keyboard or the names ($Lang)"
$wrong | Set-Content "$Out\$Lang-wrong.txt" -Encoding UTF8
exit [int]($wrong.Count -gt 0)