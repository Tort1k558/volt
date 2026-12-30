# Contrast themes, for servers only: it changes the theme of Windows. Volt has to live through the switch and to use the chosen colours.
# Usage: powershell -File tools\dev\contrast.ps1 -Exe path\Volt.exe [-Out folder]
param([Parameter(Mandatory)][string]$Exe, [string]$Out = "$env:TEMP\volt-contrast")
if (-not $env:CI) { 'This script changes the theme of Windows and belongs on a server (CI=true).'; exit 2 }
$env:VOLT_NO_ELEVATE = '1'; New-Item -ItemType Directory $Out -Force | Out-Null; $wrong = 0
Add-Type -AssemblyName System.Drawing
Add-Type 'using System; using System.Runtime.InteropServices; public static class Win { [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h, int x, int y, int w, int hh, bool r); [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h); [DllImport("user32.dll")] public static extern uint GetSysColor(int i); }'
$p = Start-Process $Exe -ArgumentList '--theme=light' -PassThru; Start-Sleep 14; $p.Refresh()
foreach ($theme in 'hcblack', 'hcwhite') {
  Start-Process "C:\Windows\Resources\Ease of Access Themes\$theme.theme"; Start-Sleep 14; Get-Process SystemSettings -ErrorAction SilentlyContinue | Stop-Process -Force
  if ($p.HasExited) { "CONTRAST WRONG: Volt ended with $($p.ExitCode) when $theme was switched on"; $wrong++; break }
  [Win]::MoveWindow($p.MainWindowHandle, 20, 10, 1280, 800, $true) | Out-Null; [Win]::SetForegroundWindow($p.MainWindowHandle) | Out-Null; Start-Sleep 3
  $b = New-Object Drawing.Bitmap 1240, 740; $g = [Drawing.Graphics]::FromImage($b); $g.CopyFromScreen(40, 60, 0, 0, $b.Size); $g.Dispose(); $b.Save("$Out\$theme.png")
  $c = [Win]::GetSysColor(5); $window = [Drawing.Color]::FromArgb($c -band 255, ($c -shr 8) -band 255, ($c -shr 16) -band 255); $same = 0; $all = 0
  for ($y = 0; $y -lt 740; $y += 5) { for ($x = 0; $x -lt 1240; $x += 5) { $all++; $q = $b.GetPixel($x, $y); if ([Math]::Abs($q.R - $window.R) + [Math]::Abs($q.G - $window.G) + [Math]::Abs($q.B - $window.B) -lt 12) { $same++ } } }
  $share = [int](100 * $same / $all); "CONTRAST $theme`: $share % of the window has the background of Windows"; if ($share -lt 75) { "CONTRAST WRONG: other colours in $theme"; $wrong++ }
}
if (-not $p.HasExited) { $p.Kill() }
"$wrong wrong in contrast themes"; exit [int]($wrong -gt 0)
