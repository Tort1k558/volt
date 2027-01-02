# The first start as an ordinary user sees it, and starts with damaged files. For a server only: it removes the data of Volt, makes an
# account and clicks. Servers run everything elevated, so Volt gets a token without administrator rights, like the one Windows gives to programs.
# Usage: powershell -File tools\dev\first-start.ps1 -V <folder with Volt.exe, not portable> [-Out folder]
param([Parameter(Mandatory)][string]$V, [string]$Out = 'C:\shots')
if (-not $env:CI) { 'This script removes the data of Volt and belongs on a server (CI=true).'; exit 2 }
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
$script:wrong = 0; function Say($x) { "FIRST $x" }; function Check([bool]$ok, [string]$what) { if ($ok) { "FIRST   ok     $what" } else { $script:wrong++; "FIRST   WRONG  $what" } }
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

function Table($file, $table) { python -c "import sqlite3,sys;p=sys.argv[1];c=sqlite3.connect(p);c.execute('pragma wal_checkpoint(truncate)');r=c.execute('select rootpage from sqlite_master where name=?',(sys.argv[2],)).fetchone();z=c.execute('pragma page_size').fetchone()[0];c.close();f=open(p,'r+b');f.seek((r[0]-1)*z);f.write(b'\xff'*z);f.close()" $file $table }
function Settings($text, $folder = $data) { New-Item -ItemType Directory $folder -Force | Out-Null; $text | Set-Content "$folder\settings.json" -Encoding ascii }
function Traces { @(logman query -ets | Select-String 'Volt_') -join '; ' }

Say '=== the first start, answered with no'
Clean; $w = $words.ru; $id = Limited '--lang=ru --theme=light'; $h = Wait-Main $id; Start-Sleep 8
Check ([T]::Level($id) -like 'elevated=0*level=2000') "runs with ordinary rights [$([T]::Level($id))]"; Check (-not (Get-Process consent -ErrorAction SilentlyContinue)) 'Windows does not ask before there is a window'
Check ((Has $h $w.'admin.ask') -and -not (Has $h $w.'update.ask')) 'asks about the rights, one question at a time'; Photo $h 600 700 'first-ru-light-600'; Photo $h 1280 800 'first-ru-light-1280'
Click $h $w.'update.ask.no'; Start-Sleep 2; Check (-not (Has $h $w.'admin.ask') -and -not (Has $h $w.'update.ask')) 'after "no" nothing more is asked on the first day'; Check ((Stored) -like 'AskAdmin=False AlwaysAdmin=False*') "stored: $(Stored)"; Photo $h 1280 800 'after-no-ru-light-1280'
Shut $id | Out-Null
$j = Get-Content "$data\settings.json" -Raw | ConvertFrom-Json; $j.FirstUsedUtc = (Get-Date).ToUniversalTime().AddDays(-2).ToString('o'); [IO.File]::WriteAllText("$data\settings.json", ($j | ConvertTo-Json -Depth 8)); $id = Limited '--lang=ru --theme=light'; $h = Wait-Main $id; Start-Sleep 8
Check ((Has $h $w.'update.ask') -and -not (Has $h $w.'admin.ask')) 'two days later: the question about updates'; Photo $h 1280 800 'later-ru-light-1280'; Click $h $w.'update.ask.no'; Start-Sleep 2; Check (-not (Has $h $w.'update.ask')) 'then nothing is asked'; Shut $id | Out-Null
$id = Limited '--lang=ru --theme=light'; $h = Wait-Main $id; Start-Sleep 8; Check (($h -ne [IntPtr]::Zero) -and -not (Has $h $w.'admin.ask') -and -not (Has $h $w.'update.ask') -and -not (Has $h $w.'admin.declined') -and -not (Get-Process consent -ErrorAction SilentlyContinue)) 'the second start asks nothing'; Shut $id | Out-Null

Say '=== closed without an answer, then yes'
Clean; $w = $words.en; $id = Limited '--lang=en --theme=dark'; $h = Wait-Main $id; Start-Sleep 7; Photo $h 600 700 'first-en-dark-600'; Photo $h 1280 800 'first-en-dark-1280'; Shut $id | Out-Null
$id = Limited '--lang=en --theme=dark'; $h = Wait-Main $id; Start-Sleep 7; Check (Has $h $w.'admin.ask') 'asked again'
Click $h $w.'admin.ask.yes'; Start-Sleep 6; $asked = [bool](Get-Process consent -ErrorAction SilentlyContinue); Check $asked 'yes: now Windows asks'
if ($asked) { Stop-Process -Name consent -Force; Start-Sleep 4; Check ((Main $id) -ne [IntPtr]::Zero -and (Has $h $w.'admin.ask') -and (Stored) -like 'AskAdmin=True*') 'refused there: Volt stays, and so does the question' }
# Nobody can say yes to Windows on a server. So the elevated copy is started here with the arguments Volt gives it.
$n = Start-Process "$V\Volt.exe" -ArgumentList "--after=$id", '--create-elevated-launcher', '--lang=en', '--theme=dark' -PassThru; Start-Sleep 5; Check ((Main $n.Id) -eq [IntPtr]::Zero) 'the elevated copy waits for the first one'
Shut $id | Out-Null; $h = Wait-Main $n.Id; Start-Sleep 6; Check (($h -ne [IntPtr]::Zero) -and -not (Has $h $w.'admin.ask')) 'then it opens and does not ask'; schtasks /Query /TN 'Volt (administrator)' 2>&1 | Out-Null; Check ($LASTEXITCODE -eq 0) 'and has set up its start without a question'; Photo $h 1280 800 'after-yes-en-dark-1280'
foreach ($always in $false, $true) { $j = Get-Content "$data\settings.json" -Raw | ConvertFrom-Json; $j.AlwaysAdmin = $always; $j.AskAdmin = $false; [IO.File]::WriteAllText("$data\settings.json", ($j | ConvertTo-Json -Depth 8)); $id = Limited '--lang=en'; Start-Sleep 9; Check (-not (Get-Process -Id $id -ErrorAction SilentlyContinue) -and -not $n.HasExited) "an ordinary second start leads to the running one (always=$always)"; Stop-Process -Id $id -Force -ErrorAction SilentlyContinue }
Shut $n.Id | Out-Null; $id = Limited '--lang=en'; Start-Sleep 12; Check ((Volts) -like '*elevated=1*') "from now on Volt starts with the rights: $((Volts) -join '; ')"

Say '=== an installation from before'
Clean; Settings '{"AlwaysAdmin":true,"AutoRecordIntroduced":true,"BackgroundMinutes":45}'; $id = Limited '--lang=en --theme=light'; Start-Sleep 6; Check ([bool](Get-Process consent -ErrorAction SilentlyContinue)) 'Windows asks at the start, as before'
Get-Process consent -ErrorAction SilentlyContinue | Stop-Process -Force; $h = Wait-Main $id 20; Start-Sleep 6; Check ((Has $h $w.'admin.declined') -and -not (Has $h $w.'admin.ask')) 'refused: a notice and no card'; Photo $h 1280 800 'existing-declined'
Click $h $w.'admin.declined.never'; Start-Sleep 2; Check ((Stored) -like 'AskAdmin=False AlwaysAdmin=False*') "not asked again: $(Stored)"; Shut $id | Out-Null

Say '=== an account without any administrator rights'
Clean; $pw = 'Aa1!' + [Guid]::NewGuid().ToString('N').Substring(0, 9); net user voltguest $pw /add | Out-Null
try { $c = New-Object Management.Automation.PSCredential "$env:COMPUTERNAME\voltguest", (ConvertTo-SecureString $pw -AsPlainText -Force); $p = Start-Process "$V\Volt.exe" -ArgumentList '--lang=en', '--theme=light' -Credential $c -WorkingDirectory $V -PassThru; $h = Wait-Main $p.Id; Start-Sleep 10; Check ($h -ne [IntPtr]::Zero) "starts [$([T]::Level($p.Id))]"; Say "card: $(Has $h $w.'admin.ask')"; Photo $h 1280 800 'guest-first'; Click $h $w.'update.ask.no'; Start-Sleep 3; Check (-not (Has $h $w.'admin.ask')) 'no is taken'; Photo $h 1280 800 'guest-after-no' } catch { Say "could not be tried: $($_.Exception.Message)" }
Clean; net user voltguest /delete | Out-Null

$env:VOLT_NO_ELEVATE = '1'
Say '=== damaged recordings after a proper end, with and without the background recording'
foreach ($back in 'true', 'false') { foreach ($table in 'sessions', 'ix_test_runs_kind') {
  Clean; Settings "{`"AlwaysAdmin`":false,`"AutoRecordIntroduced`":true,`"BackgroundRecording`":$back,`"AutoRecordGames`":false,`"CheckUpdates`":false}"
  $p = Start-Process "$V\Volt.exe" -ArgumentList '--lang=en', '--demo' -PassThru; $h = Wait-Main $p.Id; Start-Sleep 12; Shut $p.Id | Out-Null; Table "$data\volt.db" $table
  $p = Start-Process "$V\Volt.exe" -ArgumentList '--lang=en', '--page=stress' -PassThru; $h = Wait-Main $p.Id; Start-Sleep 12; Check (Has $h $w.'db.damagedNow') "$table, background $back`: told"; if ($table -eq 'sessions') { Photo $h 1280 800 "damaged-background-$back" }; Shut $p.Id | Out-Null
  $p = Start-Process "$V\Volt.exe" -ArgumentList '--lang=en' -PassThru; $h = Wait-Main $p.Id; Start-Sleep 12; Check ((Like $h $w.'db.recovered') -and @(Get-ChildItem $data -Filter 'volt-broken*.db').Count -eq 1) '  the next start sets the file aside'; Shut $p.Id | Out-Null
} }

Say '=== a copy of winget with its data beside the program'
$g = 'C:\t\WinGet\Packages\Tort1k558.Volt_x'; New-Item -ItemType Directory $g -Force | Out-Null; Copy-Item "$V\*" $g -Recurse -Force; Set-Content "$g\portable.txt" ''; Settings '{"AlwaysAdmin":false,"CheckUpdates":false,"BackgroundMinutes":45}' "$g\data"
$p = Start-Process "$g\Volt.exe" -ArgumentList '--lang=en' -PassThru; $h = Wait-Main $p.Id; Start-Sleep 9; Check ((Stored "$g\data\settings.json") -like '*AutoRecordIntroduced=True') "settings are stored: $(Stored "$g\data\settings.json")"; $gone = $true; try { [IO.File]::Delete("$g\Volt.deps.json"); [IO.File]::Delete((Get-ChildItem $g -Recurse -File -Filter *.jsonl | Select-Object -First 1).FullName) } catch { $gone = $false }; Check (-not $gone) 'its program files are held'; Shut $p.Id | Out-Null

Say '=== recordings of a newer version in a chosen folder'
Clean; New-Item -ItemType Directory C:\t\own -Force | Out-Null; Settings '{"AlwaysAdmin":false,"AutoRecordIntroduced":true,"CheckUpdates":false,"DataDirectory":"C:\\t\\own"}'
python -c "import sqlite3;c=sqlite3.connect(r'C:\t\own\volt.db');c.executescript('create table schema_migrations(version integer primary key, applied_utc text not null);insert into schema_migrations values(9999,\'x\');pragma user_version=9999;');c.commit()"
$p = Start-Process "$V\Volt.exe" -ArgumentList '--lang=en' -PassThru; Start-Sleep 14; $said = (Dialogs $p.Id) -join '; '; Check ($said -like '*newer version of Volt*') "told: $said"; Photo $null 0 0 'newer-own-folder'; Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue

Say '=== crackling and hitches'
Clean; Settings '{"AlwaysAdmin":false,"AutoRecordIntroduced":true,"CheckUpdates":false,"BackgroundRecording":false,"AutoRecordGames":false,"CloseAsked":true}'
$p = Start-Process "$V\Volt.exe" -ArgumentList '--lang=en', '--page=dpc' -PassThru; $h = Wait-Main $p.Id; Start-Sleep 9; Click $h $w.'dpc.run'; Start-Sleep 7; $running = Traces; Check ($running -ne '') "measures: $running"; Shut $p.Id | Out-Null; Start-Sleep 1; Check ((Traces) -eq '') "closed in the middle: no trace is left '$(Traces)'"
$p = Start-Process "$V\Volt.exe" -ArgumentList '--lang=en', '--page=dpc' -PassThru; $h = Wait-Main $p.Id; Start-Sleep 9; Click $h $w.'dpc.run'
Add-Type 'using System; using System.Runtime.InteropServices; public static class K { [DllImport("user32.dll")] public static extern void keybd_event(byte k, byte s, uint f, UIntPtr e); public static void Mark() { foreach (byte k in new byte[] { 0x11, 0x12, 0x4D }) keybd_event(k, 0, 0, UIntPtr.Zero); foreach (byte k in new byte[] { 0x4D, 0x12, 0x11 }) keybd_event(k, 0, 2, UIntPtr.Zero); } }'
foreach ($i in 1..3) { Start-Sleep 25; [K]::Mark() }; Start-Sleep 2; Check (Has $h ($w.'dpc.said' -replace '\{0\}', '3')) 'Ctrl+Alt+M is counted'; Start-Sleep 60; Photo $h 1280 800 'dpc-result'; Say "answer: $((Texts $h | Where-Object { $_.Length -gt 25 } | Select-Object -First 9) -join ' | ')"; Check ((Traces) -eq '') 'no trace is left'; Shut $p.Id | Out-Null
Clean; "$script:wrong wrong at the first start"; exit [int]($script:wrong -gt 0)