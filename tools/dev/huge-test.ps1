# Deleted files behind the seventh terabyte of a virtual drive: are they found, and how much memory does it take (-Limit in MB)?
# The map of such a drive alone has 256 MB, and beta.23 needed 818 MB. For servers of GitHub only.
param([Parameter(Mandatory)][string]$Cli, [int]$Terabytes = 8, [string[]]$Cases = @('ntfs', 'exfat', 'exfat/32K', 'exfat/4096', 'fat32'), [int]$Files = 400, [int]$Limit = 0)
$ErrorActionPreference = 'Continue'
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'Only on a server of GitHub.' }
$work = 'C:\huge'; New-Item -ItemType Directory $work -Force | Out-Null; $wrong = 0
fsutil behavior set DisableDeleteNotify NTFS 1 | Out-Null
Add-Type -TypeDefinition @'
using System; using System.IO; using System.Runtime.InteropServices;
public static class Pics {
    // The drive only has to believe that the room is taken: nothing is written into it.
    public static void Fill(string path, long size) { using (var f = new FileStream(path, FileMode.Create, FileAccess.Write)) f.SetLength(size); }
    public static void Make(string folder, int count) { for (int i = 0; i < count; i++) { var d = new byte[60000 + i * 97]; new Random(1000 + i).NextBytes(d); byte[] h = { 0x89, 0x50, 0x4E, 0x47, 13, 10, 26, 10 }; h.CopyTo(d, 0); using (var f = new FileStream(Path.Combine(folder, "photo " + i.ToString("0000") + ".png"), FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough)) f.Write(d, 0, d.Length); } }
    public static int Same(string folder, int count) { int same = 0; for (int i = 0; i < count; i++) { var found = Directory.GetFiles(folder, "photo " + i.ToString("0000") + "*.png", SearchOption.AllDirectories); if (found.Length == 0) continue; var d = new byte[60000 + i * 97]; new Random(1000 + i).NextBytes(d); byte[] h = { 0x89, 0x50, 0x4E, 0x47, 13, 10, 26, 10 }; h.CopyTo(d, 0); var r = File.ReadAllBytes(found[0]); if (r.Length != d.Length) continue; bool ok = true; for (int k = 0; k < d.Length; k++) if (d[k] != r[k]) { ok = false; break; } if (ok) same++; } return same; }
}
'@
function Step($what) { "HUGE   $((Get-Date).ToString('HH:mm:ss')) $what" }
function Part([string[]]$lines) { $lines | Set-Content "$work\dp.txt" -Encoding ascii; $o = diskpart /s "$work\dp.txt"; if ($LASTEXITCODE) { "HUGE diskpart: $(($o | Select-Object -Last 2) -join ' ')" } }
foreach ($case in $Cases) {
    $fs, $unit = $case.Split('/'); $disk = "$work\d.vhdx"; $tb = if ($fs -eq 'fat32') { [Math]::Min(1, $Terabytes) } else { $Terabytes }
    Part "create vdisk file=$disk maximum=$($tb * 1048576 - 1024) type=expandable", "select vdisk file=$disk", 'attach vdisk', 'convert gpt', 'create partition primary', "format fs=$fs $(if ($unit) { "unit=$unit" }) quick", 'assign letter=W'
    if ($fs -eq 'fat32') { Part "select vdisk file=$disk", 'select partition 2', 'assign letter=W'; Part "select vdisk file=$disk", 'select partition 1', 'assign letter=W'; "HUGE format: $((cmd /c 'format W: /FS:FAT32 /Q /V:X /Y 2>&1' | Select-Object -Last 3) -join ' ')" }
    $drive = [IO.DriveInfo]::new('W:\'); if (-not $drive.IsReady) { "HUGE $case`: Windows did not make the drive"; $wrong++; Part "select vdisk file=$disk", 'detach vdisk'; Remove-Item $disk -Force -ErrorAction SilentlyContinue; continue }
    Step "drive made, cluster $((Get-Volume W).AllocationUnitSize)"; New-Item -ItemType Directory W:\Photos | Out-Null
    if ($fs -ne 'fat32') { try { [Pics]::Fill('W:\filler.bin', $drive.AvailableFreeSpace - 20GB) } catch { "HUGE $case`: filler $($_.Exception.InnerException.Message)" } }
    Step 'room taken'
    [Pics]::Make('W:\Photos', $Files); Write-VolumeCache W; Start-Sleep 2; Remove-Item 'W:\Photos\*' -Force; Write-VolumeCache W; Start-Sleep 3
    Step 'files written and deleted'
    foreach ($how in 'table', 'content') {
        $out = "$work\out"; Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue; $a = @('recover', 'W:', $out, 'noshadow') + $(if ($how -eq 'content') { 'content' }); 
        $p = Start-Process $Cli -ArgumentList $a -PassThru -WindowStyle Hidden -RedirectStandardOutput "$work\o.txt" -RedirectStandardError "$work\e.txt"; $null = $p.Handle; $most = 0; $clock = [Diagnostics.Stopwatch]::StartNew()
        while (-not $p.HasExited -and $clock.Elapsed.TotalSeconds -lt 300) { Start-Sleep -Milliseconds 100; $p.Refresh(); if (-not $p.HasExited) { $most = [Math]::Max($most, $p.PrivateMemorySize64) } }; $ended = $p.HasExited; if (-not $ended) { $p.Kill() }
        $same = if (Test-Path $out) { [Pics]::Same($out, $Files) } else { 0 }; $first = Get-Content "$work\o.txt" -ErrorAction SilentlyContinue | Where-Object { $_ -match '^found' } | Select-Object -First 1; $good = $ended -and $same -ge $Files * 0.97 -and (-not $Limit -or $most / 1MB -le $Limit); if (-not $good) { $wrong++ }
        "HUGE $(if ($good) { 'ok   ' } else { 'WRONG' }) $case $tb TB, $how`: $same of $Files back, $([int]$clock.Elapsed.TotalSeconds) s, most memory $([int]($most / 1MB)) MB, ended $ended; $first"
        Get-Content "$work\e.txt" -ErrorAction SilentlyContinue | Select-Object -First 5 | ForEach-Object { "HUGE   $_" }
    }
    Part "select vdisk file=$disk", 'detach vdisk'; "HUGE   the drive took $([int]((Get-Item $disk).Length / 1MB)) MB"; Remove-Item $disk -Force -ErrorAction SilentlyContinue
}
"$wrong wrong"; if ($wrong) { exit 1 }; exit 0
