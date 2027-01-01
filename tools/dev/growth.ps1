# Does Volt grow while it runs for hours? Needs administrator rights (all sensors, as most users run it).
# One line a minute: memory, handles (also by kind, which names the cause when they rise), GDI and USER objects, processor time.
# -Scene tray: alone in the tray. -Scene game: overlay and panel beside a game that is recorded; -Game is the program of tools/dev/fakegame.
# -PeriodMs below 1000 does nothing: Volt never polls more often than once a second.
param([Parameter(Mandatory)][string]$Volt, [int]$Minutes = 40, [int]$PeriodMs = 250, [string]$Log = "$env:TEMP\volt-growth.log", [ValidateSet('tray', 'game')][string]$Scene = 'tray', [string]$Game = '')
. "$PSScriptRoot\quiet.ps1"
if (-not ('Growth' -as [type])) { Add-Type @'
using System; using System.Collections.Generic; using System.Runtime.InteropServices;
public static class Growth {
    [DllImport("user32.dll")] public static extern uint GetGuiResources(IntPtr process, uint kind);
    [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int kind, IntPtr buffer, int size, out int needed);
    [DllImport("ntdll.dll")] static extern int NtQueryObject(IntPtr handle, int kind, IntPtr buffer, int size, out int needed);
    static Dictionary<int, string> names;
    static Dictionary<int, string> Names() {
        int size = 1 << 20, needed; IntPtr b = Marshal.AllocHGlobal(size); var d = new Dictionary<int, string>();
        try {
            if (NtQueryObject(IntPtr.Zero, 3, b, size, out needed) != 0) return d;
            int count = Marshal.ReadInt32(b); long at = b.ToInt64() + 8;
            for (int i = 0; i < count; i++) {
                IntPtr p = new IntPtr(at); int length = (ushort)Marshal.ReadInt16(p), most = (ushort)Marshal.ReadInt16(p, 2);
                d[Marshal.ReadByte(p, 90)] = Marshal.PtrToStringUni(Marshal.ReadIntPtr(p, 8), length / 2);
                at = (at + 104 + most + 7) & ~7L;
            }
            return d;
        } finally { Marshal.FreeHGlobal(b); }
    }
    public static string Kinds(int pid) {
        names = names ?? Names(); int size = 16 << 20, needed;
        while (true) {
            IntPtr b = Marshal.AllocHGlobal(size);
            try {
                int status = NtQuerySystemInformation(64, b, size, out needed);
                if (status == unchecked((int)0xC0000004)) { size = Math.Max(size * 2, needed + (1 << 20)); continue; }
                if (status != 0) return "?";
                long count = Marshal.ReadInt64(b); var by = new SortedDictionary<string, int>(StringComparer.Ordinal);
                for (long i = 0; i < count; i++) {
                    IntPtr e = new IntPtr(b.ToInt64() + 16 + i * 40);
                    if (Marshal.ReadInt64(e, 8) != pid) continue;
                    string name; int type = (ushort)Marshal.ReadInt16(e, 30); if (!names.TryGetValue(type, out name)) name = "type" + type;
                    int n; by.TryGetValue(name, out n); by[name] = n + 1;
                }
                var parts = new List<string>(); foreach (var x in by) parts.Add(x.Key + "=" + x.Value); return string.Join(",", parts);
            } finally { Marshal.FreeHGlobal(b); }
        }
    }
}
'@ }
$work = "$env:TEMP\volt-growth"; Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue; Remove-Item $Log -ErrorAction SilentlyContinue
Copy-Item $Volt $work -Recurse; Set-Content "$work\portable.txt" ''; New-Item -ItemType Directory "$work\data" -Force | Out-Null
$more = if ($Scene -eq 'game') { '"AutoRecordGames":true,"ExtraGames":["voltfakegame"],"OverlayOnGame":true,"PanelOpen":true,"PanelInTray":true' } else { '"AutoRecordGames":false' }
[IO.File]::WriteAllText("$work\data\settings.json", "{`"PeriodMs`":$PeriodMs,`"CheckUpdates`":false,`"AlwaysAdmin`":false,$more,`"AutoRecordIntroduced`":true,`"WelcomeDismissed`":true}")
# Not VOLT_START_MINIMIZED: that leaves out the icon in the tray, which is drawn anew with every temperature.
$env:VOLT_NO_ELEVATE = '1'; $env:VOLT_START_MINIMIZED = ''
$p = Start-Process "$work\Volt.exe" -ArgumentList '--minimized' -PassThru; $null = $p.Handle
if ($Scene -eq 'game') { Start-Sleep 15; $g = Start-Process $Game -ArgumentList ($Minutes * 60 + 120), "$work\game.csv", 'x', 'x', 'many' -PassThru -WindowStyle Hidden }
'minute private set handles threads cpu db_KB wal_KB gdi user presentmon_MB kinds' | Set-Content $Log -Encoding utf8
# .NET lets more or less rubbish pile up depending on the cache: without this an odd result could not be explained.
Get-CimInstance Win32_Processor | Select-Object -First 1 | ForEach-Object { "processor $($_.Name.Trim()), $($_.NumberOfLogicalProcessors) threads, L3 $($_.L3CacheSize) KB; scene $Scene" } | Add-Content $Log
for ($m = 1; $m -le $Minutes -and -not $p.HasExited; $m++) {
    Start-Sleep 60; $p.Refresh(); if ($p.HasExited) { "ENDED with code $($p.ExitCode)" | Add-Content $Log; break }
    $db = (Get-Item "$work\data\volt.db" -ErrorAction SilentlyContinue).Length; $wal = (Get-ChildItem "$work\data" -Filter '*.log' -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum
    $pm = (Get-Process PresentMon -ErrorAction SilentlyContinue | Measure-Object PrivateMemorySize64 -Sum).Sum
    "$m $([Math]::Round($p.PrivateMemorySize64 / 1MB, 1)) $([int]($p.WorkingSet64 / 1MB)) $($p.HandleCount) $($p.Threads.Count) $([Math]::Round($p.TotalProcessorTime.TotalSeconds, 1)) $([int]($db / 1KB)) $([int]($wal / 1KB)) $([Growth]::GetGuiResources($p.Handle, 0)) $([Growth]::GetGuiResources($p.Handle, 1)) $([int]($pm / 1MB)) $([Growth]::Kinds($p.Id))" | Add-Content $Log
}
if ($g -and -not $g.HasExited) { Stop-Process -Id $g.Id -Force }
if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force }; Start-Sleep 2; Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue; 'done' | Add-Content $Log
