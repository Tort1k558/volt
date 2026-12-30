# Real documents on a virtual drive whose tables are wiped before it is formatted: found, the same bytes, the right extension?
# exFAT and not NTFS: the table of NTFS lies deeper in the drive, and a part of it would help. For servers of GitHub only.
param([Parameter(Mandatory)][string]$Cli, [string]$Fs = 'exfat')
$ErrorActionPreference = 'Continue'; $ProgressPreference = 'SilentlyContinue'
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'Only on a server of GitHub.' }
$work = 'C:\docs'; New-Item -ItemType Directory $work -Force | Out-Null; $disk = "$work\d.vhd"
git clone -q --depth 1 --filter=blob:none --sparse https://github.com/apache/poi "$work\poi" 2>&1 | Out-Null; git -C "$work\poi" sparse-checkout set test-data 2>&1 | Out-Null
git clone -q --depth 1 --filter=blob:none --sparse https://github.com/apache/tika "$work\tika" 2>&1 | Out-Null; git -C "$work\tika" sparse-checkout set --no-cone '**/test-documents/*' 2>&1 | Out-Null
$kinds = 'doc','xls','ppt','msg','vsd','docx','xlsx','pptx','docm','xlsm','pptm','dotx','xltx','ppsx','xlsb','vsdx','odt','ods','odp','pdf','rtf'
$seen = @{}; $files = @(); foreach ($k in $kinds) { $n = 0; foreach ($f in Get-ChildItem $work\poi, $work\tika -Recurse -File -Filter "*.$k" | Where-Object { $_.Extension -eq ".$k" -and $_.Length -gt 4096 -and $_.Length -lt 8MB -and $_.Name -notmatch 'clusterfuzz|fuzz|trunc|corrupt|broken|crash' } | Sort-Object Name) { if ($n -ge 40) { break }; $h = (Get-FileHash $f.FullName).Hash; if ($seen[$h]) { continue }; $seen[$h] = 1; $n++; $files += [pscustomobject]@{ Path = $f.FullName; Name = $f.Name; Kind = $k; Hash = $h; Length = $f.Length } } }
"DOCS $Fs files $($files.Count), $([int](($files | Measure-Object Length -Sum).Sum / 1MB)) MB"
function Part([string[]]$lines) { $lines | Set-Content "$work\dp.txt" -Encoding ascii; $o = diskpart /s "$work\dp.txt"; if ($LASTEXITCODE) { "DOCS diskpart: $(($o | Select-Object -Last 2) -join ' ')" } }
Part "create vdisk file=$disk maximum=1500 type=fixed", "select vdisk file=$disk", 'attach vdisk', 'create partition primary', "format fs=$Fs quick", 'assign letter=W'
$noise = New-Object byte[] (64MB); (New-Object Random 5).NextBytes($noise); [IO.File]::WriteAllBytes('W:\first.bin', $noise)
$i = 0; foreach ($f in $files) { Copy-Item $f.Path "W:\$i.$($f.Kind)"; $i++ }; Write-VolumeCache W; Start-Sleep 2
Part "select vdisk file=$disk", 'detach vdisk'; Start-Sleep 1
$w = [IO.File]::Open($disk, 'Open', 'ReadWrite'); $z = New-Object byte[] (1MB); $w.Position = 1MB; for ($i = 0; $i -lt 41; $i++) { $w.Write($z, 0, $z.Length) }; $w.Dispose()
Part "select vdisk file=$disk", 'attach vdisk'; Start-Sleep 2; Part "select vdisk file=$disk", 'select partition 1', "format fs=$Fs quick", 'assign letter=W'; Start-Sleep 2
$o = & $Cli recover W: "$work\out" content noshadow 2>$null; "DOCS $Fs $(($o | Where-Object { $_ -match '^found' }) -replace ';.*', ''); $($o | Where-Object { $_ -match 'saved' } | Select-Object -First 1)"
$back = @(Get-ChildItem "$work\out" -Recurse -File -ErrorAction SilentlyContinue); $have = @{}; foreach ($b in $back) { $have[(Get-FileHash $b.FullName).Hash] = $b }
$heads = @{}; foreach ($b in $back) { $x = [IO.File]::OpenRead($b.FullName); $c = New-Object byte[] 2048; $r = $x.Read($c, 0, 2048); $x.Dispose(); $k = [Convert]::ToBase64String($c, 0, $r); if (-not $heads[$k]) { $heads[$k] = $b } }
$sameAll = 0; $rightAll = 0; $lostAll = 0; $locked = 0
foreach ($g in $files | Group-Object Kind) { $exact = 0; $right = 0; $longer = 0; $shorter = 0; $lost = 0; $notes = @()
  foreach ($f in $g.Group) { $b = $have[$f.Hash]; if ($b) { $exact++ } else { $x = [IO.File]::OpenRead($f.Path); $c = New-Object byte[] 2048; $r = $x.Read($c, 0, 2048); $x.Dispose(); $b = $heads[[Convert]::ToBase64String($c, 0, $r)]; if (-not $b) { $lost++; $notes += "lost $($f.Name) $($f.Length)" } elseif ($b.Length -gt $f.Length) { $longer++; $notes += "longer by $($b.Length - $f.Length) $($f.Name) $($f.Length)" } else { $shorter++; $notes += "shorter by $($f.Length - $b.Length) $($f.Name) $($f.Length)" } }
    if ($b) { if ($b.Extension.TrimStart('.') -eq $f.Kind) { $right++ } elseif ($b.Name -match '^password') { $locked++ } else { $notes += "called $($b.Extension) $($f.Name)" } } }
  $sameAll += $exact; $rightAll += $right; $lostAll += $lost
  "DOCS $Fs $($g.Name): $($g.Count) files, same $exact, longer $longer, shorter $shorter, lost $lost, right extension $right"; $notes | Select-Object -First 9 | ForEach-Object { "DOCS    $_" } }
"DOCS $Fs all: $($files.Count) files, same $sameAll, lost $lostAll, right extension $rightAll, with a password $locked"
if ($files.Count -lt 350) { 'the files could not be fetched, nothing was checked'; exit 1 }
# A few in the collections have a byte or an unused sector behind their end, or a wrong name of their own.
$bad = $lostAll -gt 0 -or $sameAll -lt $files.Count * 0.97 -or $rightAll + $locked -lt $files.Count * 0.98; "$([int]$bad) wrong"; exit [int]$bad
