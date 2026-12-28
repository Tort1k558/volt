# A dying drive disappears in the middle of the copy and comes back: does the copy go on from there, and is it right in the end?
# Detaches a virtual disk while it is being read. Runs on the servers of GitHub only.
param([Parameter(Mandatory)][string]$Cli)
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This attaches disks and runs on the servers of GitHub only.' }
$base = 'C:\t\volt-copy'; New-Item -ItemType Directory $base -Force | Out-Null; $bad = 0
function Run-DiskScript([string[]]$lines) { $lines | Set-Content "$base\dp.txt" -Encoding ascii; $o = diskpart.exe /s "$base\dp.txt"; if ($LASTEXITCODE) { "diskpart failed: $($o -join ' ')" } }
# Asked through WMI, the first answer took longer than the whole copy on some servers, and the drive was pulled out too late.
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class Io { [StructLayout(LayoutKind.Sequential)] struct C { public ulong R, W, O, Rb, Wb, Ob; } [DllImport("kernel32.dll")] static extern bool GetProcessIoCounters(IntPtr p, out C c);
 public static long Written(IntPtr p) { C c; return GetProcessIoCounters(p, out c) ? (long)c.Wb : 0; } }
"@
foreach ($fs in 'ntfs', 'fat32', 'exfat') {
    "=== $fs"; $file = "$base\$fs.vhd"; $m = "V:"; $to = "$base\to-$fs"; New-Item -ItemType Directory $to -Force | Out-Null
    Run-DiskScript "create vdisk file=`"$file`" maximum=5000 type=fixed", 'attach vdisk', 'create partition primary', "format fs=$fs quick label=voltcopy", "assign letter=V"
    $r = New-Object Random 5; $b = New-Object byte[] (4MB); 1..150 | ForEach-Object { $r.NextBytes($b); [IO.File]::WriteAllBytes("$m\file $_.bin", $b) }
    Write-VolumeCache V -ErrorAction SilentlyContinue; Start-Sleep 2
    for ($try = 1; $try -le 3; $try++) {
    $p = Start-Process $Cli -ArgumentList 'recover', 'copy', 'V:\', "`"$to`"" -PassThru -NoNewWindow -RedirectStandardOutput "$base\1.txt" -RedirectStandardError "$base\1e.txt"; $null = $p.Handle
    # Out it goes as soon as a good part has been copied. The length of the copy tells nothing: it grows in leaps.
    for ($i = 0; $i -lt 600 -and -not $p.HasExited; $i++) { if ([Io]::Written($p.Handle) -gt 350MB) { break }; Start-Sleep -Milliseconds 50 }
    if (-not $p.HasExited) { break }
    "attempt ${try}: the copy was over before the drive could be pulled out"; Remove-Item "$to\*" -Force -ErrorAction SilentlyContinue
    }
    $watch = [Diagnostics.Stopwatch]::StartNew(); Run-DiskScript "select vdisk file=`"$file`"", 'detach vdisk'
    if (-not $p.WaitForExit(120000)) { $p.Kill(); 'WRONG the copy did not notice within two minutes'; $bad++ }
    $first = "$(Get-Content "$base\1.txt", "$base\1e.txt")"; "after pulling out, $([int]$watch.Elapsed.TotalSeconds) s: $first"
    if ($first -notmatch 'ended early: source') { 'WRONG not told that the drive is gone'; $bad++ }
    $done = if ($first -match 'copied ([\d.]+) ?%') { [double]$Matches[1] } else { 0 }
    Run-DiskScript "select vdisk file=`"$file`"", 'attach vdisk'; Start-Sleep 4
    if (-not (Test-Path "$m\file 1.bin")) { Run-DiskScript "select vdisk file=`"$file`"", 'select partition 1', "assign letter=V"; Start-Sleep 2 }
    # Windows looks into a drive that appears, and writes to it.
    Set-Content "$m\written by Windows.txt" 'a little'; Write-VolumeCache V -ErrorAction SilentlyContinue
    Get-ChildItem V:\ | Out-Null; [IO.File]::ReadAllBytes("$m\file 3.bin").Length | Out-Null; Start-Sleep 2
    $watch.Restart(); $second = "$(& $Cli recover copy V:\ $to 2>&1)"; "again, $([Math]::Round($watch.Elapsed.TotalSeconds, 1)) s: $second"
    $images = @(Get-ChildItem $to -Filter *.img); if ($images.Count -ne 1) { "WRONG it began anew: $($images.Name -join ', ')"; $bad++ }
    # Servers differ a lot in speed; what counts is that the drive went away on the way.
    if ($done -lt 3 -or $done -ge 100) { "WRONG $done % copied before: too little for the test, or not true"; $bad++ }
    if ($second -notmatch 'ended early: no') { 'WRONG not finished'; $bad++ }
    $out = "$base\out"; Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue; & $Cli recover ($images | Sort-Object LastWriteTime | Select-Object -Last 1).FullName $out 2>&1 | Where-Object { "$_" -match '^found|rror' }
    $right = 0; 1..150 | ForEach-Object { $f = "$out\files\file $_.bin"; if ((Test-Path $f) -and (Get-FileHash $f).Hash -eq (Get-FileHash "$m\file $_.bin").Hash) { $right++ } }
    "files right in the copy: $right of 150"; if ($right -ne 150) { 'WRONG files'; $bad++ }
    Run-DiskScript "select vdisk file=`"$file`"", 'detach vdisk'; Start-Sleep 1; Remove-Item $file, $to, $out -Recurse -Force -ErrorAction SilentlyContinue
}
# The drive for the copy is too small, or cannot take such a file at all.
$file = "$base\source.vhd"; Run-DiskScript "create vdisk file=`"$file`" maximum=5000 type=fixed", 'attach vdisk', 'create partition primary', 'format fs=ntfs quick label=voltcopy', 'assign letter=V'
$r = New-Object Random 6; $b = New-Object byte[] (4MB); 1..150 | ForEach-Object { $r.NextBytes($b); [IO.File]::WriteAllBytes("V:\file $_.bin", $b) }; Write-VolumeCache V -ErrorAction SilentlyContinue
foreach ($fs in 'ntfs', 'exfat', 'fat32') {
    "=== target $fs"; $target = "$base\target-$fs.vhd"
    Run-DiskScript "create vdisk file=`"$target`" maximum=$(if ($fs -eq 'ntfs') { 1000 } else { 6000 }) type=expandable", 'attach vdisk', 'create partition primary', "format fs=$fs quick label=volttarget", 'assign letter=W'
    # Something else fills the drive; it can be deleted afterwards.
    fsutil file createnew W:\filler.bin $(if ($fs -eq 'ntfs') { 600MB } elseif ($fs -eq 'exfat') { 3000MB } else { 1MB }) | Out-Null
    $watch = [Diagnostics.Stopwatch]::StartNew(); $first = "$(& $Cli recover copy V:\ W:\ 2>&1)"; "first, $([Math]::Round($watch.Elapsed.TotalSeconds, 1)) s: $first"
    "on the target: $((Get-ChildItem W:\ -File | ForEach-Object { "$($_.Name) $([int]($_.Length / 1MB)) MB" }) -join ', ')"
    if ($fs -eq 'fat32') { if ($first -notmatch 'large') { 'WRONG not told that FAT32 cannot take such a file'; $bad++ }; if (Get-ChildItem W:\ -Filter *.img) { 'WRONG a stump was left'; $bad++ } }
    else {
        if ($first -notmatch 'ended early: full') { 'WRONG not told that there is no room'; $bad++ }
        Remove-Item W:\filler.bin; $watch.Restart(); $second = "$(& $Cli recover copy V:\ W:\ 2>&1)"; "after making room, $([Math]::Round($watch.Elapsed.TotalSeconds, 1)) s: $second"
        $images = @(Get-ChildItem W:\ -Filter *.img); if ($images.Count -ne 1) { "WRONG it began anew: $($images.Name -join ', ')"; $bad++ }
        if ($second -notmatch 'ended early: no') { 'WRONG not finished'; $bad++ }
        $out = "$base\out"; Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue; & $Cli recover ($images | Sort-Object LastWriteTime | Select-Object -Last 1).FullName $out 2>&1 | Where-Object { "$_" -match 'rror' }
        $right = 0; 1..150 | ForEach-Object { $f = "$out\files\file $_.bin"; if ((Test-Path $f) -and (Get-FileHash $f).Hash -eq (Get-FileHash "V:\file $_.bin").Hash) { $right++ } }
        "files right in the copy: $right of 150"; if ($right -ne 150) { 'WRONG files'; $bad++ }; Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue
    }
    Run-DiskScript "select vdisk file=`"$target`"", 'detach vdisk'; Start-Sleep 1; Remove-Item $target -Force -ErrorAction SilentlyContinue
}
Run-DiskScript "select vdisk file=`"$file`"", 'detach vdisk'; Start-Sleep 1; Remove-Item $file -Force -ErrorAction SilentlyContinue
"$bad wrong"
