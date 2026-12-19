# Captures the Volt main window to a PNG. Usage: shot.ps1 -Out file.png [-ProcessId id]
param([string]$Out = "shot.png", [int]$ProcessId = 0, [int]$Width = 0, [int]$Height = 0)
Add-Type -AssemblyName System.Drawing
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class Win {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int size);
}
"@
$p = if ($ProcessId) { Get-Process -Id $ProcessId } else { Get-Process Volt | Select-Object -First 1 }
$h = $p.MainWindowHandle
if ($Width -gt 0) { [void][Win]::SetWindowPos($h, [IntPtr]::Zero, 40, 40, $Width, $Height, 0x14); Start-Sleep -Seconds 2 }
$r = New-Object Win+RECT
[void][Win]::DwmGetWindowAttribute($h, 9, [ref]$r, 16)
$w = $r.R - $r.L; $hgt = $r.B - $r.T
$full = New-Object Win+RECT
[void][Win]::GetWindowRect($h, [ref]$full)
$bmp = New-Object System.Drawing.Bitmap ($full.R - $full.L), ($full.B - $full.T)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$hdc = $g.GetHdc()
[void][Win]::PrintWindow($h, $hdc, 2)
$g.ReleaseHdc($hdc)
$crop = $bmp.Clone((New-Object System.Drawing.Rectangle ($r.L - $full.L), ($r.T - $full.T), $w, $hgt), $bmp.PixelFormat)
$crop.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
"saved $Out ${w}x$hgt"
