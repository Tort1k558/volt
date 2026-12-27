# A partition is gone: do its files come back? Real partitions on virtual disks, deleted or lost with the whole table.
# Runs on the servers of GitHub only.
param([Parameter(Mandatory)][string]$Python, [Parameter(Mandatory)][string]$Cli, [string]$Volt = "", [string]$Pictures = "")
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This attaches disks and runs on the servers of GitHub only.' }
$env:PYTHONIOENCODING = 'utf-8'; [Console]::OutputEncoding = [Text.Encoding]::UTF8
$base = 'C:\t\volt-rec'; New-Item -ItemType Directory $base -Force | Out-Null; $bad = 0
function Run-DiskScript([string[]]$lines) { $lines | Set-Content "$base\dp.txt" -Encoding ascii; $o = diskpart.exe /s "$base\dp.txt"; if ($LASTEXITCODE) { "diskpart failed: $($o -join ' ')" } }
foreach ($case in 'ntfs-clean', 'ntfs-delete', 'exfat-clean', 'fat32-delete', 'ntfs-clean-gpt', 'two-clean', 'ntfs-beginning', 'fat32-first', 'exfat-first', 'far-clean-gpt') {
    "=== $case"; $fs = ($case -split '-')[0]; $file = "$base\$case.vhd"; $gpt = $case -match 'gpt|two'; $far = $case -match 'far' # the second partition begins 2.5 GB behind the first: too far to be noticed at once
    # "clean" empties the first megabyte of a disk. Below 4 GB Windows lets partitions begin within it, above right behind it.
    $size = if ($case -match '^(ntfs|exfat)-clean$|far') { 5000 } else { 1200 }
    $parts = @(); if ($far) { $parts += , @('ntfs', 400); $parts += , @('ntfs', 500) } elseif ($fs -eq 'two') { $parts += , @('ntfs', 400); $parts += , @('exfat', 500) } else { $parts += , @($fs, $(if ($case -match 'beginning') { 1197 } else { 600 })) }
    Run-DiskScript (@("create vdisk file=`"$file`" maximum=$size type=fixed", 'attach vdisk') + $(if ($gpt) { 'convert gpt' } else { 'convert mbr' }))
    $k = 0
    foreach ($p in $parts) {
        $k++; $m = "$base\m-$case-$k"; New-Item -ItemType Directory $m -Force | Out-Null
        Run-DiskScript "select vdisk file=`"$file`"", "create partition primary size=$($p[1])$(if ($far -and $k -eq 2) { " offset=$(3000 * 1024)" })", "format fs=$($p[0]) quick label=volt$k", "assign mount=`"$m`""
        & $Python "$PSScriptRoot\recovery-test.py" fill $m "$base\$case-$k.json" 120 $p[0]; & $Python "$PSScriptRoot\recovery-test.py" all $m "$base\$case-$k.json"
        mountvol $m /L | ForEach-Object { Write-VolumeCache -Path $_.Trim() -ErrorAction SilentlyContinue }
    }
    Start-Sleep 2; $disk = (Get-Disk | Where-Object Location -eq $file).Number; $before = @(& $Cli recover partitions | Where-Object { $_ -notmatch ' unknown ' }).Count # room nobody has used is no lost partition
    if ($case -match 'clean') { Run-DiskScript "select vdisk file=`"$file`"", 'clean' }
    else { Run-DiskScript "select vdisk file=`"$file`"", 'select partition 1', 'delete partition override' }
    if ($case -match 'beginning') {
        # The first megabytes of the disk are overwritten as well, as by a tool that writes a new system there.
        Run-DiskScript "select vdisk file=`"$file`"", 'detach vdisk'; $s = [IO.File]::OpenWrite($file); $s.Position = 0; $s.Write((New-Object byte[] (1MB + 8192)), 0, 1MB + 8192); $s.Close(); Run-DiskScript "select vdisk file=`"$file`"", 'attach vdisk'; Start-Sleep 2
        $disk = (Get-Disk | Where-Object Location -eq $file).Number
    }
    if ($case -match 'first') {
        # Only the very first sector of the partition is gone; the spare header has to do.
        Run-DiskScript "select vdisk file=`"$file`"", 'detach vdisk'; $s = [IO.File]::Open($file, 'Open', 'ReadWrite'); $h = New-Object byte[] 512; $at = -1
        for ($i = 0; $i -lt 8192; $i++) { $s.Position = 512L * $i; $null = $s.Read($h, 0, 512); if ($h[510] -eq 0x55 -and $h[511] -eq 0xAA -and [Text.Encoding]::ASCII.GetString($h, 3, 5) -match 'MSDOS|EXFAT') { $at = $i; break } }
        "first sector of the partition: $at"; $s.Position = 512L * $at; $s.Write((New-Object byte[] 512), 0, 512); $s.Close(); Run-DiskScript "select vdisk file=`"$file`"", 'attach vdisk'; Start-Sleep 2
        $disk = (Get-Disk | Where-Object Location -eq $file).Number
    }
    Start-Sleep 2; $watch = [Diagnostics.Stopwatch]::StartNew(); $found = @(& $Cli recover partitions | Where-Object { $_ -match "PhysicalDrive$disk\|" })
    "lost partitions before: $before, now on this disk: $($found.Count) in $([int]$watch.Elapsed.TotalMilliseconds) ms: $($found -join ' ; ')"
    # Room behind the last partition is offered as well when it is large; it holds a partition only in the case "far".
    if (-not $far) { $found = @($found | Where-Object { $_ -notmatch ' unknown ' }) }
    if ($found.Count -ne $parts.Count -or $before) { "WRONG number of partitions"; $bad++ }
    for ($i = 0; $i -lt [Math]::Min($found.Count, $parts.Count); $i++) {
        $out = "$base\out"; Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue
        & $Cli recover ($found[$i] -split ' ')[0] $out 2>&1 | Where-Object { "$_" -match '^found|^saved|rror' }
        $said = & $Python "$PSScriptRoot\recovery-test.py" compare $out "$base\$case-$($i + 1).json"; $line = $said | Where-Object { $_ -match 'content identical' }; "    $line"
        if (-not ($line -match 'deleted (\d+): content identical (\d+), own name \d+, also folder (\d+)') -or [int]$Matches[3] -lt [int]$Matches[1]) { 'WRONG not every file came back in its place'; $bad++ }
    }
    if ($case -match 'two|ntfs-clean-gpt') {
        # The disk as one file, as other programs copy it: a fixed .vhd is just that with 512 bytes behind.
        Run-DiskScript "select vdisk file=`"$file`"", 'detach vdisk'; Start-Sleep 2; Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue
        & $Cli recover $file $out 2>&1 | Where-Object { "$_" -match '^found|rror' }
        for ($i = 1; $i -le $parts.Count; $i++) {
            $line = & $Python "$PSScriptRoot\recovery-test.py" compare $out "$base\$case-$i.json" | Where-Object { $_ -match 'content identical' }; "    from the image of the whole disk, partition ${i}: $line"
            if (-not ($line -match 'deleted (\d+): content identical (\d+), own name (\d+)') -or [int]$Matches[2] -lt [int]$Matches[1] -or [int]$Matches[3] -lt [int]$Matches[1]) { 'WRONG the image of the whole disk does not give all files'; $bad++ }
        }
        Run-DiskScript "select vdisk file=`"$file`"", 'attach vdisk'; Start-Sleep 2
    }
    if ($case -eq 'ntfs-delete' -and $found.Count) {
        # First a copy, then the search in it: nothing may get lost on this way either.
        New-Item -ItemType Directory "$base\copy" -Force | Out-Null; & $Cli recover copy ($found[0] -split ' ')[0] "$base\copy" 2>&1 | Select-Object -Last 1
        Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue; & $Cli recover (Get-ChildItem "$base\copy" -Filter *.img | Select-Object -First 1).FullName $out 2>&1 | Where-Object { "$_" -match '^found|rror' }
        $line = & $Python "$PSScriptRoot\recovery-test.py" compare $out "$base\$case-1.json" | Where-Object { $_ -match 'content identical' }; "    from the copy: $line"
        if (-not ($line -match 'deleted (\d+): content identical (\d+), own name \d+, also folder (\d+)') -or [int]$Matches[3] -lt [int]$Matches[1]) { 'WRONG the copy does not give all files'; $bad++ }
        Remove-Item "$base\copy" -Recurse -Force -ErrorAction SilentlyContinue
        if ($Volt) { $env:VOLT_NO_ELEVATE = '1'; foreach ($lang in 'ru', 'en') { $v = Start-Process "$Volt\Volt.exe" -ArgumentList "--snapshot=$Pictures\$lang", '--snapshot-pages=recovery', '--snapshot-wait=6000', "--lang=$lang", '--size=1200x800' -PassThru -WindowStyle Hidden; if (-not $v.WaitForExit(90000)) { Stop-Process -Id $v.Id -Force; 'WRONG no picture'; $bad++ } } }
    }
    Run-DiskScript "select vdisk file=`"$file`"", 'detach vdisk'; Start-Sleep 1; Remove-Item $file, "$base\out" -Recurse -Force -ErrorAction SilentlyContinue
}
"$bad wrong"