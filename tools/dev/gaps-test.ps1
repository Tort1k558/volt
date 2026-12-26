# Pictures taken after others had been deleted lie in their gaps, and FAT32 forgets the pieces when they are deleted as well.
# Do they come back? Makes a virtual drive with a letter, so it runs on the servers of GitHub only. Ends with "0 wrong".
param([Parameter(Mandatory)][string]$Cli, [string]$Letter = 'W')
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This makes a drive with a letter and runs on the servers of GitHub only.' }
$ErrorActionPreference = 'Continue'; $work = 'C:\t\volt-gaps'; New-Item -ItemType Directory "$work\photos" -Force | Out-Null; $wrong = 0
python -m pip install --quiet pillow numpy 2>&1 | Out-Null
@"
import numpy as np, sys
from PIL import Image
r = np.random.default_rng(5)
for i in range(1, 281):
    w, h = [(2400, 1600), (3000, 2000), (3600, 2400)][r.integers(3)]
    low = r.integers(0, 255, (h // 40, w // 40, 3), dtype=np.uint8); im = np.asarray(Image.fromarray(low).resize((w, h), 3)).astype(np.int16) + r.integers(-int(r.integers(6, 30)), 30, (h, w, 3))
    Image.fromarray(im.clip(0, 255).astype(np.uint8)).save(sys.argv[1] + f'/IMG_{i:04}.JPG', quality=92)
"@ | Set-Content "$work\make.py"
python "$work\make.py" "$work\photos"; $all = @(Get-ChildItem "$work\photos" | Sort-Object Name); if ($all.Count -ne 280) { 'the pictures could not be made'; exit 1 }
$hash = @{}; $all | ForEach-Object { $hash[(Get-FileHash $_.FullName).Hash] = $_.Name }
function Run-DiskScript([string[]]$lines) { $lines | Set-Content "$work\dp.txt" -Encoding ascii; $o = diskpart.exe /s "$work\dp.txt"; if ($LASTEXITCODE) { "diskpart failed: $($o -join ' ')" } }
$disk = "$work\d.vhd"; $folder = "${Letter}:\DCIM\100CANON"
function Take($f) { [IO.File]::WriteAllBytes("$folder\$($f.Name)", [IO.File]::ReadAllBytes($f.FullName)); Start-Sleep -Milliseconds 60 } # the clock of FAT is coarse
foreach ($case in @('fat32', 'deleted'), @('fat32', 'formatted'), @('exfat', 'deleted')) {
    Run-DiskScript "create vdisk file=`"$disk`" maximum=600 type=fixed", "select vdisk file=`"$disk`"", 'attach vdisk', 'create partition primary', "format fs=$($case[0]) unit=4096 quick", "assign letter=$Letter"
    New-Item -ItemType Directory $folder -Force | Out-Null; $n = 0
    foreach ($f in $all) { if ((Get-PSDrive $Letter).Free -lt $f.Length + 4MB) { break }; Take $f; $n++ }
    Write-VolumeCache $Letter; Start-Sleep 3; $gone = @($all[0..($n - 1)] | Where-Object { [int]$_.BaseName.Substring(4) % 3 -eq 0 }); $gone | ForEach-Object { Remove-Item "$folder\$($_.Name)" }; Write-VolumeCache $Letter; Start-Sleep 3
    foreach ($f in $all[$n..($all.Count - 1)]) { if ((Get-PSDrive $Letter).Free -lt $f.Length + 2MB) { break }; Take $f }
    Write-VolumeCache $Letter; Start-Sleep 2; $on = @(Get-ChildItem $folder); $pieces = @{}; $on | ForEach-Object { $pieces[$_.Name] = @(fsutil file queryextents $_.FullName | Select-String 'VCN').Count }
    if ($case[1] -eq 'formatted') { format.com "${Letter}:" "/FS:$($case[0])" /A:4096 /Q /Y /V:X | Out-Null } else { $on | ForEach-Object { Remove-Item $_.FullName } }; Write-VolumeCache $Letter; Start-Sleep 3
    $o = & $Cli recover "${Letter}:\" "$work\out" noshadow $(if ($case[1] -eq 'formatted') { 'content' }) 2>&1 | ForEach-Object { "$_" }
    $right = @{}; foreach ($v in Get-ChildItem "$work\out\files" -Recurse -File -ErrorAction SilentlyContinue) { $h = $hash[(Get-FileHash $v.FullName).Hash]; if ($h) { $right[$h] = 1 } }
    $whole = @($on | Where-Object { $pieces[$_.Name] -eq 1 }); $cut = @($on | Where-Object { $pieces[$_.Name] -gt 1 })
    $w = @($whole | Where-Object { $right[$_.Name] }).Count; $c = @($cut | Where-Object { $right[$_.Name] }).Count
    # 0.191 brought none of those in pieces back on FAT32; 27 of 29 were measured afterwards. exFAT remembers the pieces.
    $good = $w -eq $whole.Count -and $cut.Count -ge 10 -and $c -ge $cut.Count * $(if ($case[0] -eq 'exfat') { 1 } else { 0.8 }); if (-not $good) { $wrong++ }
    "$(if ($good) { 'ok   ' } else { 'WRONG' }) $($case -join ', '): in one piece $w of $($whole.Count), in pieces $c of $($cut.Count); $(($o | Where-Object { $_ -match '^found' }) -replace '; trim.*', ''); $((($o | Where-Object { $_ -match '^\s+(FileTable|Content) ' }) | ForEach-Object { $_.Trim() }) -join ', ')"
    $cut | Where-Object { -not $right[$_.Name] } | Select-Object -First 6 | ForEach-Object { "      missing $($_.Name), $($pieces[$_.Name]) pieces" }
    Run-DiskScript "select vdisk file=`"$disk`"", 'detach vdisk'; Start-Sleep 1; Remove-Item $disk, "$work\out" -Recurse -Force -ErrorAction SilentlyContinue
}
# Many files in few folders on small clusters: each folder lies in pieces far apart. 0.193 lost more than half of the files like that.
Run-DiskScript "create vdisk file=`"$disk`" maximum=8000 type=expandable", "select vdisk file=`"$disk`"", 'attach vdisk', 'create partition primary', 'format fs=fat32 unit=4096 quick', "assign letter=$Letter"
$block = New-Object byte[] 1500000; $random = New-Object Random 2; $random.NextBytes($block); $block[0] = 0xFF; $block[1] = 0xD8; $block[2] = 0xFF; $block[3] = 0xE0
function Fill([int]$from, [int]$to) { for ($i = $from; $i -lt $to; $i++) { $d = "${Letter}:\F$([Math]::Floor($i / 400))"; if ($i % 400 -eq 0) { New-Item -ItemType Directory $d | Out-Null }; $s = [IO.File]::Create(('{0}\A{1:000000}.JPG' -f $d, $i)); $s.Write($block, 0, $random.Next(400000, 1500000)); $s.Close() } }
Fill 0 3200; Write-VolumeCache $Letter; Start-Sleep 5; for ($i = 0; $i -lt 3200; $i += 3) { Remove-Item ('{0}:\F{1}\A{2:000000}.JPG' -f $Letter, [Math]::Floor($i / 400), $i) }; Write-VolumeCache $Letter; Start-Sleep 5; Fill 3200 4400; Write-VolumeCache $Letter; Start-Sleep 20
$there = @(Get-ChildItem "${Letter}:\F*" -Directory | ForEach-Object { Get-ChildItem $_.FullName -File }).Count; Remove-Item "${Letter}:\F*" -Recurse -Force; Write-VolumeCache $Letter; Start-Sleep 10
$watch = [Diagnostics.Stopwatch]::StartNew(); $o = & $Cli recover "${Letter}:\" noshadow 2>&1 | ForEach-Object { "$_" }; $found = if ("$o" -match 'found (\d+) in') { [int]$Matches[1] } else { 0 }
$good = $there -gt 3000 -and $found -ge $there; if (-not $good) { $wrong++ }; "$(if ($good) { 'ok   ' } else { 'WRONG' }) folders in pieces: $there files were deleted with their folders, $found found in $([int]$watch.Elapsed.TotalSeconds) s"
Run-DiskScript "select vdisk file=`"$disk`"", 'detach vdisk'; Start-Sleep 1; Remove-Item $disk -Force -ErrorAction SilentlyContinue
# A folder is deleted, a new one takes its place and is deleted as well: whose name do the pictures get?
foreach ($fs in 'fat32', 'exfat') {
    Run-DiskScript "create vdisk file=`"$disk`" maximum=600 type=fixed", "select vdisk file=`"$disk`"", 'attach vdisk', 'create partition primary', "format fs=$fs quick", "assign letter=$Letter"
    foreach ($name in 'Summer', 'Winter') { New-Item -ItemType Directory "${Letter}:\$name" | Out-Null; $all | Select-Object -First 10 | ForEach-Object { Copy-Item $_.FullName "${Letter}:\$name\" }; Write-VolumeCache $Letter; Start-Sleep 3; Remove-Item "${Letter}:\$name" -Recurse -Force; Write-VolumeCache $Letter; Start-Sleep 3 }
    & $Cli recover "${Letter}:\" "$work\out" noshadow 2>&1 | Out-Null; $names = @(Get-ChildItem "$work\out\files" -Recurse -File -ErrorAction SilentlyContinue | Group-Object { $_.Directory.Name } | ForEach-Object { "$($_.Name) $($_.Count)" })
    $good = $names.Count -eq 1 -and $names[0] -eq 'Winter 10'; if (-not $good) { $wrong++ }; "$(if ($good) { 'ok   ' } else { 'WRONG' }) $fs, two folders in one place: $($names -join ', ')"
    Run-DiskScript "select vdisk file=`"$disk`"", 'detach vdisk'; Start-Sleep 1; Remove-Item $disk, "$work\out" -Recurse -Force -ErrorAction SilentlyContinue
}
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
"$wrong wrong"
