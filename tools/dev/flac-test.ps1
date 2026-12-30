# Real FLAC files on a virtual drive whose tables are wiped before it is formatted: only the content is left. For servers of GitHub only.
param([Parameter(Mandatory)][string]$Cli, [string]$Fs = 'exfat')
$ErrorActionPreference = 'Continue'; $ProgressPreference = 'SilentlyContinue'
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'Only on a server of GitHub.' }
$work = 'C:\flac'; New-Item -ItemType Directory $work, "$work\in" -Force | Out-Null; $disk = "$work\d.vhd"
git clone -q --depth 1 https://github.com/ietf-wg-cellar/flac-test-files "$work\set" 2>&1 | Out-Null
$files = @(Get-ChildItem "$work\set\subset" -Filter *.flac | Where-Object Length -lt 12MB); "FLAC files $($files.Count), $([int](($files | Measure-Object Length -Sum).Sum / 1MB)) MB"; if (-not $files) { 'FLAC the files could not be fetched, nothing was checked'; exit 1 }
function Part([string[]]$lines) { $lines | Set-Content "$work\dp.txt" -Encoding ascii; $o = diskpart /s "$work\dp.txt"; if ($LASTEXITCODE) { "FLAC diskpart: $(($o | Select-Object -Last 2) -join ' ')" } }
Part "create vdisk file=$disk maximum=1500 type=fixed", "select vdisk file=$disk", 'attach vdisk', 'create partition primary', "format fs=$Fs quick", 'assign letter=W'
$noise = New-Object byte[] (64MB); (New-Object Random 5).NextBytes($noise); [IO.File]::WriteAllBytes('W:\first.bin', $noise)
foreach ($f in $files) { Copy-Item $f.FullName "W:\$($f.Name)" }; Write-VolumeCache W; Start-Sleep 2
Part "select vdisk file=$disk", 'detach vdisk'; Start-Sleep 1
$s = [IO.File]::Open($disk, 'Open', 'ReadWrite'); $s.Position = 2MB; $z = New-Object byte[] (1MB); for ($i = 0; $i -lt 40; $i++) { $s.Write($z, 0, $z.Length) }
$s.Position = 1MB; $s.Write($z, 0, $z.Length); $s.Dispose()
Part "select vdisk file=$disk", 'attach vdisk'; Start-Sleep 2; Part "select vdisk file=$disk", 'select partition 1', "format fs=$Fs quick", 'assign letter=W'; Start-Sleep 2
$w = [Diagnostics.Stopwatch]::StartNew(); $o = & $Cli recover W: "$work\out" content noshadow 2>$null; "FLAC $Fs took $([int]$w.Elapsed.TotalSeconds) s; $(($o | Where-Object { $_ -match '^found' }) -replace ';.*', '')"
$o | Where-Object { $_ -match 'flac|saved' } | Select-Object -First 6 | ForEach-Object { "FLAC   $_" }
$back = @(Get-ChildItem "$work\out" -Recurse -File -Filter *.flac -ErrorAction SilentlyContinue); $exact = 0; $tail = 0; $lost = @(); $have = @{}; foreach ($b in $back) { $have[(Get-FileHash $b.FullName).Hash] = $b }
foreach ($f in $files) {
    if ($have.ContainsKey((Get-FileHash $f.FullName).Hash)) { $exact++; continue }
    $r = [IO.File]::ReadAllBytes($f.FullName); $hit = $false
    foreach ($b in $back | Where-Object { $_.Length -ge $r.Length -and $_.Length -lt $r.Length + 70000 }) { $x = [IO.File]::ReadAllBytes($b.FullName); $same = $true; for ($k = 0; $k -lt $r.Length; $k += 997) { if ($x[$k] -ne $r[$k]) { $same = $false; break } }; if ($same) { $hit = $true; break } }
    if ($hit) { $tail++ } else { $lost += "$($f.Name) $([int]($f.Length / 1KB)) KB" }
}
"FLAC $Fs`: $exact of $($files.Count) the same to the last byte, $tail with something behind, $($lost.Count) lost; found as flac $($back.Count)"; $lost | Select-Object -First 12 | ForEach-Object { "FLAC   lost: $_" }
"$($files.Count - $exact) wrong"; if ($exact -ne $files.Count) { exit 1 }; exit 0
