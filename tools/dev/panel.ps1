# The panel in a real window: where it comes back after every kind of end, the keys, scaling and resolution, and that it never takes the
# focus or covers a film. For a server only: it removes the data of Volt, moves the mouse and changes the screen.
# Usage: powershell -File tools\dev\panel.ps1 -V <folder with Volt.exe, not portable> [-Out folder]
param([Parameter(Mandatory)][string]$V, [string]$Out = 'C:\shots')
if (-not $env:CI) { 'This script changes the screen and belongs on a server (CI=true).'; exit 2 }
$ErrorActionPreference = 'Continue'; New-Item -ItemType Directory $Out -Force | Out-Null
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type @"
using System; using System.Collections.Generic; using System.Runtime.InteropServices; using System.Text;
public static class T {
  [DllImport("advapi32.dll", SetLastError=true)] static extern bool OpenProcessToken(IntPtr p, uint a, out IntPtr t);
  [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
  [DllImport("kernel32.dll", SetLastError=true)] static extern IntPtr OpenProcess(uint a, bool i, int pid);
  [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
  [DllImport("advapi32.dll", SetLastError=true)] static extern bool CreateRestrictedToken(IntPtr t, uint f, uint a, IntPtr b, uint c, IntPtr d, uint e, IntPtr g, out IntPtr n);
  [DllImport("advapi32.dll", SetLastError=true)] static extern bool SetTokenInformation(IntPtr t, int c, IntPtr i, int l);
  [DllImport("advapi32.dll", SetLastError=true)] static extern bool GetTokenInformation(IntPtr t, int c, IntPtr i, int l, out int n);
  [DllImport("advapi32.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern bool ConvertStringSidToSid(string s, out IntPtr p);
  [DllImport("advapi32.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(string s, uint r, out IntPtr d, IntPtr l);
  [DllImport("advapi32.dll")] static extern bool GetSecurityDescriptorDacl(IntPtr d, out bool p, out IntPtr a, out bool f);
  [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)] struct SI { public int cb; public string r, desk, title; public int x,y,xs,ys,xc,yc,fa,fl; public short sw, r2; public IntPtr r3, i, o, e; }
  [StructLayout(LayoutKind.Sequential)] struct PI { public IntPtr p, t; public int pid, tid; }
  [DllImport("advapi32.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern bool CreateProcessAsUser(IntPtr t, string a, StringBuilder c, IntPtr pa, IntPtr ta, bool i, uint f, IntPtr e, string d, ref SI s, out PI p);
  static void Set(IntPtr t, int cls, IntPtr ptr, int extra) { int n = cls == 25 ? 16 : 8; IntPtr m = Marshal.AllocHGlobal(16); Marshal.WriteInt64(m, 0, ptr.ToInt64()); Marshal.WriteInt64(m, 8, extra); if (!SetTokenInformation(t, cls, m, n)) Console.WriteLine("token class " + cls + ": " + Marshal.GetLastWin32Error()); }
  public static int Limited(string cmd, string dir, string user) {
    IntPtr t, r, sid, sd, acl; bool a, b; OpenProcessToken(GetCurrentProcess(), 0xF01FF, out t);
    if (!CreateRestrictedToken(t, 4, 0, IntPtr.Zero, 0, IntPtr.Zero, 0, IntPtr.Zero, out r)) return -Marshal.GetLastWin32Error();
    ConvertStringSidToSid("S-1-16-8192", out sid); Set(r, 25, sid, 0x20);
    ConvertStringSidToSid(user, out sid); Set(r, 4, sid, 0);
    ConvertStringSecurityDescriptorToSecurityDescriptor("D:(A;;GA;;;" + user + ")(A;;GA;;;SY)", 1, out sd, IntPtr.Zero); GetSecurityDescriptorDacl(sd, out a, out acl, out b); Set(r, 6, acl, 0);
    var s = new SI(); s.cb = Marshal.SizeOf(typeof(SI)); s.desk = "winsta0\\default"; PI p;
    if (!CreateProcessAsUser(r, null, new StringBuilder(cmd), IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero, dir, ref s, out p)) return -Marshal.GetLastWin32Error(); return p.pid; }
  public static string Level(int pid) { IntPtr h = OpenProcess(0x1000, false, pid), t; int n; if (h == IntPtr.Zero) return "gone"; if (!OpenProcessToken(h, 8, out t)) return "no token"; IntPtr m = Marshal.AllocHGlobal(256); string s = "";
    if (GetTokenInformation(t, 20, m, 4, out n)) s += "elevated=" + Marshal.ReadInt32(m); if (GetTokenInformation(t, 18, m, 4, out n)) s += " type=" + Marshal.ReadInt32(m); if (GetTokenInformation(t, 25, m, 256, out n)) { IntPtr q = Marshal.ReadIntPtr(m); s += " level=" + Marshal.ReadInt32(q, 8).ToString("X"); } CloseHandle(h); return s; }
  public delegate bool W(IntPtr h, IntPtr l); [DllImport("user32.dll")] static extern bool EnumWindows(W w, IntPtr l); [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int p); [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n); [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  public static List<string> Windows(int pid) { var l = new List<string>(); EnumWindows((h, x) => { int p; GetWindowThreadProcessId(h, out p); if (p == pid && IsWindowVisible(h)) { var s = new StringBuilder(300); GetWindowText(h, s, 300); var c = new StringBuilder(100); GetClassName(h, c, 100); l.Add(h.ToInt64() + "|" + c + "|" + s); } return true; }, IntPtr.Zero); return l; }
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string t);
  public static string Message(IntPtr h) { string all = ""; IntPtr c = IntPtr.Zero; while ((c = FindWindowEx(h, c, "Static", null)) != IntPtr.Zero) { var s = new StringBuilder(2000); GetWindowText(c, s, 2000); all += s; } return all; }
  [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h, int x, int y, int w, int hh, bool r); [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h); [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, int x, int y, uint d, UIntPtr e); [DllImport("user32.dll")] public static extern IntPtr PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l); [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
}
"@
[T]::SetProcessDPIAware() | Out-Null; $AE = [System.Windows.Automation.AutomationElement]; $TS = [System.Windows.Automation.TreeScope]; $CT = [System.Windows.Automation.ControlType]
$me = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value; $data = "$env:LOCALAPPDATA\Volt"
$words = @{}; foreach ($l in 'en', 'ru') { $words[$l] = [IO.File]::ReadAllText("$PSScriptRoot\..\..\src\Volt.Core\Localization\ui.$l.json", [Text.Encoding]::UTF8) | ConvertFrom-Json }
$script:wrong = 0; function Say($x) { "PANEL $x" }; function Check([bool]$ok, [string]$what) { if ($ok) { "PANEL   ok     $what" } else { $script:wrong++; "PANEL   WRONG  $what" } }
function Main($id) { foreach ($w in [T]::Windows($id)) { $p = $w.Split('|'); if ($p[2] -eq 'Volt' -and $p[1] -like 'HwndWrapper*') { return [IntPtr][long]$p[0] } }; [IntPtr]::Zero }
function Wait-Main($id, $s = 40) { for ($i = 0; $i -lt $s; $i++) { $h = Main $id; if ($h -ne [IntPtr]::Zero) { return $h }; Start-Sleep 1 }; [IntPtr]::Zero }
function Texts($h) { try { $AE::FromHandle($h).FindAll($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition $AE::ControlTypeProperty, $CT::Text)) | ForEach-Object { $_.Current.Name } } catch { } }
function Has($h, $text) { [bool](Texts $h | Where-Object { $_ -eq $text }) }
function Like($h, $text) { $head = ($text -split '\{')[0]; [bool](Texts $h | Where-Object { $_.StartsWith($head) }) }
function Button($h, $name) { $AE::FromHandle($h).FindFirst($TS::Descendants, (New-Object System.Windows.Automation.AndCondition (New-Object System.Windows.Automation.PropertyCondition $AE::ControlTypeProperty, $CT::Button), (New-Object System.Windows.Automation.PropertyCondition $AE::NameProperty, $name))) }
function Click($h, $name) { $b = Button $h $name; if (-not $b) { Say "no button"; return }; [T]::SetForegroundWindow($h) | Out-Null; Start-Sleep -Milliseconds 500; $r = $b.Current.BoundingRectangle; [T]::SetCursorPos([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2)) | Out-Null; Start-Sleep -Milliseconds 300; [T]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); [T]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero) }
function Photo($h, $w, $hh, $name) { if ($w) { [T]::MoveWindow($h, 20, 20, $w, $hh, $true) | Out-Null; [T]::SetForegroundWindow($h) | Out-Null; [T]::SetCursorPos(1900, 1060) | Out-Null; Start-Sleep 2 }; $b = New-Object Drawing.Bitmap $(if ($w) { $w } else { 1920 }), $(if ($hh) { $hh } else { 1080 }); $g = [Drawing.Graphics]::FromImage($b); $o = if ($w) { 20 } else { 0 }; $g.CopyFromScreen($o, $o, 0, 0, $b.Size); $b.Save("$Out\$name.png"); $g.Dispose(); $b.Dispose() }
function Stored($f = "$data\settings.json") { if (-not (Test-Path $f)) { return 'no settings file' }; $j = Get-Content $f -Raw | ConvertFrom-Json; "AskAdmin=$($j.AskAdmin) AlwaysAdmin=$($j.AlwaysAdmin) CheckUpdates=$($j.CheckUpdates) AutoRecordIntroduced=$($j.AutoRecordIntroduced)" }
function Shut($id) { foreach ($i in 1, 2) { $h = Main $id; if ($h -ne [IntPtr]::Zero) { [T]::PostMessage($h, 0x10, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null; Start-Sleep 2 } }; for ($i = 0; $i -lt 20; $i++) { if (-not (Get-Process -Id $id -ErrorAction SilentlyContinue)) { return 'closed' }; Start-Sleep 1 }; Stop-Process -Id $id -Force; 'had to be killed' }
function Volts { Get-CimInstance Win32_Process -Filter "Name='Volt.exe' or Name='consent.exe'" | ForEach-Object { "$($_.Name) $($_.ProcessId) [$([T]::Level($_.ProcessId))] $($_.CommandLine -replace '^\S+\s*', '')" } }
function Clean { Get-Process Volt, consent -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue; Start-Sleep 2; Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue; schtasks /Delete /TN 'Volt (administrator)' /F 2>$null | Out-Null }
function Limited($more = '', $dir = $V) { $id = [T]::Limited("`"$dir\Volt.exe`" $more", $dir, $me); if ($id -le 0) { Say "could not start: $id" }; $id }
function Dialogs($id) { [T]::Windows($id) | ForEach-Object { $p = $_.Split('|'); if ($p[1] -eq '#32770') { "DIALOG: $([T]::Message([IntPtr][long]$p[0]))" } else { "window $($p[1].Substring(0, [Math]::Min(12, $p[1].Length))) '$($p[2])'" } } }
$k = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System'; $u = Get-ItemProperty $k; Say "UAC: EnableLUA=$($u.EnableLUA) ConsentPromptBehaviorAdmin=$($u.ConsentPromptBehaviorAdmin) PromptOnSecureDesktop=$($u.PromptOnSecureDesktop); script [$([T]::Level($PID))]"
icacls $V /grant '*S-1-5-32-545:(OI)(CI)M' /T /Q | Out-Null

function Settings($text) { New-Item -ItemType Directory $data -Force | Out-Null; $text | Set-Content "$data\settings.json" -Encoding ascii }
Add-Type @"
using System; using System.Text; using System.Collections.Generic; using System.Runtime.InteropServices;
public static class P {
  public struct R { public int L, T, Rr, B; }
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out R r);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
  [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
  [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
  [DllImport("user32.dll")] static extern void keybd_event(byte k, byte s, uint f, UIntPtr e);
  [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern int GetGuiResources(IntPtr p, int f);
  [DllImport("user32.dll", SetLastError=true)] public static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, IntPtr l, uint f, uint t, out IntPtr r);
  delegate bool W(IntPtr h, IntPtr l); [DllImport("user32.dll")] static extern bool EnumWindows(W w, IntPtr l); [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int p);
  public static string Rect(IntPtr h) { R r; if (!GetWindowRect(h, out r)) return "gone"; return r.L + "," + r.T + "," + r.Rr + "," + r.B; }
  public static void Press(params byte[] k) { foreach (var x in k) keybd_event(x, 0, 0, UIntPtr.Zero); for (int i = k.Length - 1; i >= 0; i--) keybd_event(k[i], 0, 2, UIntPtr.Zero); }
  public static void EndSession(int pid) { var l = new List<IntPtr>(); EnumWindows((h, x) => { int p; GetWindowThreadProcessId(h, out p); if (p == pid) l.Add(h); return true; }, IntPtr.Zero); IntPtr r; foreach (var h in l) SendMessageTimeout(h, 0x11, IntPtr.Zero, IntPtr.Zero, 2, 5000, out r); foreach (var h in l) SendMessageTimeout(h, 0x16, new IntPtr(1), IntPtr.Zero, 2, 8000, out r); }
}
"@
$setup = "$PSScriptRoot\display.ps1"; [P]::SetThreadDpiAwarenessContext([IntPtr](-4)) | Out-Null
function Drag($h, [int]$dx, [int]$dy) { [T]::SetForegroundWindow($h) | Out-Null; Start-Sleep -Milliseconds 400; $r = [P]::Rect($h).Split(','); $x = [int]$r[0] + 200; $y = [int]$r[1] + 14; [T]::SetCursorPos($x, $y) | Out-Null; Start-Sleep -Milliseconds 200; [T]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); foreach ($i in 1..10) { Start-Sleep -Milliseconds 40; [T]::SetCursorPos([int]($x + $dx * $i / 10), [int]($y + $dy * $i / 10)) | Out-Null }; Start-Sleep -Milliseconds 200; [T]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep 2 }
function Panel($id) { foreach ($x in [T]::Windows($id)) { $p = $x.Split('|'); if ($p[2] -like 'Volt * Panel') { return [IntPtr][long]$p[0] } }; [IntPtr]::Zero }
function Kept { $j = Get-Content "$data\settings.json" -Raw | ConvertFrom-Json; "open=$($j.PanelOpen) full=$($j.PanelFull) place=$($j.PanelPlace)" }
function Begin($more = '--lang=en --theme=light') { $p = Start-Process "$V\Volt.exe" -ArgumentList ($more -split ' ') -PassThru; $null = $p.Handle; $p }
function Screen($name) { $b = New-Object Drawing.Bitmap ([Windows.Forms.SystemInformation]::VirtualScreen.Width), ([Windows.Forms.SystemInformation]::VirtualScreen.Height); $g = [Drawing.Graphics]::FromImage($b); $g.CopyFromScreen(0, 0, 0, 0, $b.Size); $b.Save("$Out\$name.png"); $g.Dispose(); $b.Dispose() }
Add-Type -AssemblyName System.Windows.Forms
function Double($h) { $r = [P]::Rect($h).Split(','); [T]::SetCursorPos([int](([int]$r[0] + [int]$r[2]) / 2), [int](([int]$r[1] + [int]$r[3]) / 2)) | Out-Null; Start-Sleep -Milliseconds 300; foreach ($i in 1, 2) { [T]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); [T]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 60 }; Start-Sleep 2 }
$base = '"AlwaysAdmin":false,"AutoRecordIntroduced":true,"CheckUpdates":false,"BackgroundRecording":false,"AutoRecordGames":false,"CloseAsked":true'
$env:VOLT_NO_ELEVATE = '1'; $w = $words.en

Clean; Settings "{$base}"; $p = Begin; $h = Wait-Main $p.Id; Start-Sleep 8
Click $h $w.'panel.open'; Start-Sleep 4; $q = Panel $p.Id; Check ($q -ne [IntPtr]::Zero) "opens: $([P]::Rect($q)), $(Kept)"; Say "names: $((Texts $q) -join ' | ')"; Screen 'panel-window'
Say '=== minimised, then "Panel" again'
[P]::ShowWindow($q, 6) | Out-Null; Start-Sleep 1; Click $h $w.'panel.open'; Start-Sleep 2; Check (-not [P]::IsIconic($q)) 'comes up again'; [P]::ShowWindow($q, 9) | Out-Null; Start-Sleep 1
Say '=== full screen, keys'
[T]::MoveWindow($q, 300, 200, 700, 420, $true) | Out-Null; Start-Sleep 1; [T]::SetForegroundWindow($q) | Out-Null; Double $q; Check ([P]::Rect($q) -eq '0,0,1920,1080') "double click: $([P]::Rect($q)); $(Kept)"; Screen 'panel-full'
[P]::Press(0x1B); Start-Sleep 2; Check ([P]::Rect($q) -eq '300,200,1000,620') "Esc: $([P]::Rect($q))"
[P]::Press(0x7A); Start-Sleep 2; Check ([P]::Rect($q) -eq '0,0,1920,1080') "F11: $([P]::Rect($q))"; [P]::Press(0x7A); Start-Sleep 2; Check ([P]::Rect($q) -eq '300,200,1000,620') 'and back'
Say '=== Alt+F4 while full, then a new start'
[T]::SetForegroundWindow($q) | Out-Null; Double $q; [P]::Press(0x12, 0x73); Start-Sleep 2; Check ((Panel $p.Id) -eq [IntPtr]::Zero -and -not $p.HasExited -and (Kept) -like 'open=False*') "only the panel ends: $(Kept)"
Say (Shut $p.Id); $p = Begin; $h = Wait-Main $p.Id; Start-Sleep 9; Check ((Panel $p.Id) -eq [IntPtr]::Zero) 'closed by hand: it does not come back'
Say '=== closed together with Volt'
Click $h $w.'panel.open'; Start-Sleep 3; $q = Panel $p.Id; Say "opened anew: $([P]::Rect($q)), $(Kept)"; if ([P]::Rect($q) -eq '0,0,1920,1080') { [T]::SetForegroundWindow($q) | Out-Null; [P]::Press(0x1B); Start-Sleep 1 }; [T]::MoveWindow($q, 500, 300, 800, 460, $true) | Out-Null; Start-Sleep 1
Say (Shut $p.Id); Check ((Kept) -eq 'open=True full=False place=500,300,1300,760') (Kept); $p = Begin; $h = Wait-Main $p.Id; Start-Sleep 9; $q = Panel $p.Id; Check ([P]::Rect($q) -eq '500,300,1300,760') "comes back: $([P]::Rect($q))"; Check ([P]::GetForegroundWindow() -ne $q) 'without the focus'; Screen 'panel-back'
Say '=== Volt closed to the tray and opened again by a second start'
$j = Get-Content "$data\settings.json" -Raw | ConvertFrom-Json; $p2 = $p; Say (Shut $p.Id); $j.CloseToTray = $true; [IO.File]::WriteAllText("$data\settings.json", ($j | ConvertTo-Json -Depth 8)); $p = Begin; $h = Wait-Main $p.Id; Start-Sleep 9; $q = Panel $p.Id; [T]::PostMessage($h, 0x10, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null; Start-Sleep 4; Check (-not $p.HasExited -and (Main $p.Id) -eq [IntPtr]::Zero -and (Panel $p.Id) -ne [IntPtr]::Zero) "the panel stays: $([P]::Rect((Panel $p.Id))), $(Kept)"
Say '=== the end of Windows, Volt in the tray'
[P]::EndSession($p.Id); Start-Sleep 5; Check ($p.HasExited) 'Volt has ended'; Check ((Kept) -like 'open=True*') (Kept); if (-not $p.HasExited) { $p.Kill() }
Say '=== moved, then full, then killed'
Settings "{$base,`"PanelOpen`":true,`"PanelPlace`":`"500,300,1300,760`"}"; $p = Begin; $h = Wait-Main $p.Id; Start-Sleep 9; $q = Panel $p.Id; Drag $q (-300) 150; $at = [P]::Rect($q); $p.Kill(); Start-Sleep 2; Check ($at -ne '500,300,1300,760' -and (Kept) -eq "open=True full=False place=$at") "dragged to $at and killed: $(Kept)"
$p = Begin; $h = Wait-Main $p.Id; Start-Sleep 9; $q = Panel $p.Id; [T]::SetForegroundWindow($q) | Out-Null; Double $q; $full = [P]::Rect($q); Start-Sleep 2; $p.Kill(); Start-Sleep 2; Check ((Kept) -like 'open=True full=True*') "full ($full) and killed: $(Kept)"
Say '=== started in the tray'
foreach ($wanted in 'false', 'true') { Settings "{$base,`"PanelOpen`":true,`"PanelPlace`":`"500,300,1300,760`",`"PanelInTray`":$wanted}"; $front = [P]::GetForegroundWindow(); $p = Begin '--minimized --lang=en'; Start-Sleep 16; $q = Panel $p.Id; Check (($q -ne [IntPtr]::Zero) -eq ($wanted -eq 'true')) "wanted $wanted`: $([P]::Rect($q))"; Check ([P]::GetForegroundWindow() -eq $front) 'the focus stays'; $p.Kill(); Start-Sleep 2; Say (Kept) }
Say '=== scaling and resolution while it is open'
Settings "{$base}"; $p = Begin; $h = Wait-Main $p.Id; Start-Sleep 8; Click $h $w.'panel.open'; Start-Sleep 3; $q = Panel $p.Id; [T]::MoveWindow($q, 300, 200, 700, 420, $true) | Out-Null
foreach ($s in 125, 150, 175, 100) { & $setup -Scale $s | Out-Null; Start-Sleep 4; Say "window at $s %: $([P]::Rect($q)), dpi $([P]::GetDpiForWindow($q))"; if ($s -eq 175) { Screen 'panel-window-175' } }
[T]::SetForegroundWindow($q) | Out-Null; Double $q
Screen 'panel-full-before'; foreach ($s in 125, 150, 175, 100) { & $setup -Scale $s | Out-Null; Start-Sleep 5; Check ([P]::Rect($q) -eq '0,0,1920,1080') "full at $s %: $([P]::Rect($q)), dpi $([P]::GetDpiForWindow($q))"; if ($s -eq 175) { Screen 'panel-full-175' } }
foreach ($r in @(1280, 720), @(1600, 900), @(1920, 1080)) { Set-DisplayResolution -Width $r[0] -Height $r[1] -Force; Start-Sleep 5; Check ([P]::Rect($q) -eq "0,0,$($r[0]),$($r[1])") "full at $($r -join 'x'): $([P]::Rect($q))" }
[T]::SetForegroundWindow($q) | Out-Null; [P]::Press(0x1B); Start-Sleep 2; Say "Esc afterwards: $([P]::Rect($q))"
Say '=== a film in full screen while Volt starts in the tray and brings the panel back'
Say (Shut $p.Id); Settings "{$base,`"PanelOpen`":true,`"PanelPlace`":`"500,300,1300,760`",`"PanelInTray`":true}"
$f = New-Object Windows.Forms.Form -Property @{ FormBorderStyle = 'None'; StartPosition = 'Manual'; Bounds = (New-Object Drawing.Rectangle 0, 0, 1920, 1080); BackColor = 'DarkGreen'; Text = 'film' }; $f.Show(); $f.Activate(); [Windows.Forms.Application]::DoEvents(); [T]::SetForegroundWindow($f.Handle) | Out-Null
$p = Begin '--minimized --lang=en'; foreach ($i in 1..80) { Start-Sleep -Milliseconds 200; [Windows.Forms.Application]::DoEvents() }; $q = Panel $p.Id; Check ([P]::GetForegroundWindow() -eq $f.Handle) 'the film keeps the focus'; Screen 'panel-and-film'; $c = [Drawing.Image]::FromFile("$Out\panel-and-film.png"); $px = $c.GetPixel(900, 500); $c.Dispose(); Say "the panel is there: $([P]::Rect($q))"; Check ($px.G -gt 90 -and $px.R -lt 20) "the film is not covered: $px"; $f.Close()
Clean; "$script:wrong wrong with the panel"; exit [int]($script:wrong -gt 0)
