# Scaling, contrast theme and text size of Windows, for the checks on servers. Windows has no command for the scaling of a monitor.
# Usage: display.ps1 [-Scale 150] [-Contrast hcblack] [-Text 200]
param([int]$Scale = 0, [string]$Contrast = '', [int]$Text = 0)
if (-not $env:CI) { 'This script changes the screen and belongs on a server (CI=true).'; exit 2 }
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class Disp {
  [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint f, out uint p, out uint m);
  [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint f, ref uint p, byte[] pa, ref uint m, byte[] ma, IntPtr t);
  [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(byte[] d);
  [DllImport("user32.dll")] static extern int DisplayConfigSetDeviceInfo(byte[] d);
  [DllImport("user32.dll")] public static extern uint GetDpiForSystem();
  static readonly int[] Steps = {100,125,150,175,200,225,250,300,350,400,450,500};
  public static string Scale(int want) {
    uint p, m; GetDisplayConfigBufferSizes(2, out p, out m); var pa = new byte[72*p]; var ma = new byte[64*m]; int r = QueryDisplayConfig(2, ref p, pa, ref m, ma, IntPtr.Zero); if (r != 0 || p == 0) return "query " + r;
    var g = new byte[32]; BitConverter.GetBytes(-3).CopyTo(g, 0); BitConverter.GetBytes(32).CopyTo(g, 4); Array.Copy(pa, 0, g, 8, 12); r = DisplayConfigGetDeviceInfo(g); if (r != 0) return "get " + r;
    int min = BitConverter.ToInt32(g, 20), cur = BitConverter.ToInt32(g, 24), max = BitConverter.ToInt32(g, 28); int rec = -min; int i = Array.IndexOf(Steps, want) - rec;
    string s = "recommended " + Steps[rec] + ", now " + Steps[rec + cur] + ", most " + Steps[rec + max]; if (want == 0) return s; if (i > max) i = max;
    var x = new byte[24]; BitConverter.GetBytes(-4).CopyTo(x, 0); BitConverter.GetBytes(24).CopyTo(x, 4); Array.Copy(pa, 0, x, 8, 12); BitConverter.GetBytes(i).CopyTo(x, 20); r = DisplayConfigSetDeviceInfo(x); return s + ", set " + Steps[rec + i] + ": " + r; }
  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] public struct HC { public int cb; public int flags; public string scheme; }
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool SystemParametersInfo(uint a, uint b, ref HC c, uint f);
}
"@
if ($Scale) { "scale: $([Disp]::Scale($Scale)); then $([Disp]::Scale(0))" }
if ($Contrast) { Start-Process "C:\Windows\Resources\Ease of Access Themes\$Contrast.theme"; Start-Sleep 12; Get-Process SystemSettings, ApplicationFrameHost -ErrorAction SilentlyContinue | Stop-Process -Force
  powershell -Command "Add-Type -AssemblyName System.Windows.Forms, System.Drawing; 'contrast: ' + [Windows.Forms.SystemInformation]::HighContrast + ' window ' + [Drawing.SystemColors]::Window + ' text ' + [Drawing.SystemColors]::WindowText + ' highlight ' + [Drawing.SystemColors]::Highlight.ToArgb().ToString('X')" }
if ($Text) { New-Item 'HKCU:\Software\Microsoft\Accessibility' -Force | Out-Null; Set-ItemProperty 'HKCU:\Software\Microsoft\Accessibility' TextScaleFactor $Text -Type DWord; "text: $Text" }