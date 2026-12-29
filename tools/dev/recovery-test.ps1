# Recovery on virtual disks. Needs administrator rights. No drive letter is assigned, so no window opens.
# Nothing outside %TEMP%\volt-rec is written; the disks are detached and deleted at the end.
param([Parameter(Mandatory)][string]$Python, [Parameter(Mandatory)][string]$Cli, [string[]]$Cases = @('ntfs', 'fat32', 'fat32full', 'exfat', 'trim', 'shadow'), [string]$Log = "$env:TEMP\volt-rec.log")
. "$PSScriptRoot\quiet.ps1"
$ErrorActionPreference = 'Continue'; $env:PYTHONIOENCODING = 'utf-8'; [Console]::OutputEncoding = [Text.Encoding]::UTF8
$base = "$env:TEMP\volt-rec"; $here = Split-Path $MyInvocation.MyCommand.Path
if ($Cases.Count -eq 1) { $Cases = $Cases[0].Split(',') }
function Say($t) { $t | ForEach-Object { "$_" } | Add-Content $Log -Encoding utf8 }
function Run-DiskScript([string[]]$lines) { $f = "$base\dp.txt"; $lines | Set-Content $f -Encoding ascii; $o = diskpart.exe /s $f; if ($LASTEXITCODE) { Say "diskpart failed: $($o -join ' ')" } }
Set-Content $Log '' -Encoding utf8
New-Item -ItemType Directory -Force $base | Out-Null
# "format-ntfs-exfat": filled as NTFS, then quickly formatted as exFAT.
# "raw-ntfs": the header is wiped, the spare one is left. "dead-ntfs": both are wiped. Windows shows such a drive as RAW.
# "over-ntfs": the first 40 MB are written over, as by an image flashed onto the wrong stick.
foreach ($case in $Cases) {
    $formatted = if ($case -match '^format-(\w+)-(\w+)$') { $Matches[2] } else { '' }; $before = if ($formatted) { $Matches[1] } else { '' }
    $wound = if ($case -match '^(raw|dead|over)-(\w+)$') { $before = $Matches[2]; $Matches[1] } else { '' }
    $fs = if ($before) { $before } elseif ($case -in 'ntfs', 'trim', 'shadow') { 'ntfs' } elseif ($case -eq 'fat32full') { 'fat32' } else { $case }
    # Virtual disks keep deleted data like a hard disk; what an SSD does can only be seen on a real one.
    $file = if ($case -eq 'trim') { "$base\$case.vhdx" } else { "$base\$case.vhd" }
    $kind = if ($case -eq 'trim') { 'expandable' } else { 'fixed' }
    $size = if ($case -eq 'fat32' -or $case -match 'fat32') { if ($case -eq 'fat32full') { 1300 } else { 700 } } elseif ($case -eq 'fat32full') { 1300 } elseif ($case -eq 'shadow') { 2000 } else { 450 }
    $fill = if ($case -eq 'fat32full') { 1100 } else { 200 }   # nearly full: files lie everywhere on the volume
    $unit = if ($fs -eq 'fat32') { ' unit=4096' } else { '' }
    $m = "$base\m-$case"; $out = "$base\out-$case"; $state = "$base\$case.json"
    New-Item -ItemType Directory -Force $m | Out-Null
    Say "=== $case"
    Run-DiskScript @("create vdisk file=`"$file`" maximum=$size type=$kind", 'attach vdisk', 'create partition primary', "format fs=$fs quick label=voltrec$unit", "assign mount=`"$m`"")
    if ((Get-Item $m -Force).Attributes -notmatch 'ReparsePoint') { Say 'not mounted - skipped'; continue }
    try {
        Say (& $Python "$here\recovery-test.py" fill $m $state $fill $fs 2>&1)
        $img = "$base\$case.img"
        function Flush { mountvol $m /L | ForEach-Object { Write-VolumeCache -Path $_.Trim() -ErrorAction SilentlyContinue }; Start-Sleep 3 }
        function Try-Recover($title, $what, [string[]]$more) {
            Say "--- $title"; Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue
            Say (& $Cli recover $what $out noshadow @more 2>&1); Say (& $Python "$here\recovery-test.py" compare $out $state 2>&1)
        }
        Flush
        if ($case -eq 'shadow') {
            $volume = (mountvol $m /L | Select-Object -First 1).Trim()
            $made = Invoke-CimMethod -ClassName Win32_ShadowCopy -MethodName Create -Arguments @{ Volume = $volume; Context = 'ClientAccessible' }
            Say "shadow copy: result $($made.ReturnValue)"
        }
        if ($wound) {
            Say (& $Python "$here\recovery-test.py" all $m $state 2>&1); Flush
            if ($wound -eq 'over') { robocopy $m "$base\kept" /E /NFL /NDL /NJH /NJS /XD 'System Volume Information' '$RECYCLE.BIN' | Out-Null }
            $part = Get-Partition -DiskNumber (Get-Disk | Where-Object { $_.Location -eq $file }).Number | Where-Object Size -gt 100MB | Select-Object -First 1
            Run-DiskScript @("select vdisk file=`"$file`"", 'detach vdisk'); Start-Sleep 1
            # The disk file is a plain copy of the disk with 512 bytes behind it; nothing but this file is written to.
            Say (& $Python "$here\recovery-test.py" wound $file $part.Offset $part.Size $wound $img 2>&1)
            Try-Recover "$wound, copy of the volume" $img @()
            if ($wound -eq 'over') { Try-Recover 'over, thorough search' $img @('content'); Say (& $Python "$here\recovery-test.py" survivors $img "$base\kept" $state $out 2>&1); Remove-Item "$base\kept" -Recurse -Force; Run-DiskScript @("select vdisk file=`"$file`"", 'attach vdisk'); continue }
            # Really attached, without a letter: Windows sees a RAW volume.
            $null = Mount-DiskImage -ImagePath $file -NoDriveLetter -PassThru; Start-Sleep 3
            $back = Get-Partition -DiskNumber (Get-Disk | Where-Object { $_.Location -eq $file }).Number | Where-Object Size -gt 100MB | Select-Object -First 1
            $guid = $back.AccessPaths | Where-Object { $_ -like '\\?\Volume*' } | Select-Object -First 1
            Say "attached: $guid, Windows calls it '$((Get-Volume -Path $guid -ErrorAction SilentlyContinue).FileSystemType)', letter '$($back.DriveLetter)'"
            Try-Recover "$wound, attached drive" $guid @()
            continue
        }
        if ($formatted) {
            Say (& $Python "$here\recovery-test.py" all $m $state 2>&1)
            $unit = if ($formatted -eq 'fat32') { ' unit=4096' } else { '' }
            Run-DiskScript @("select vdisk file=`"$file`"", 'select partition 1', "format fs=$formatted quick label=voltrec$unit")
            Flush
            Say (& $Python "$here\recovery-test.py" image $m $img 2>&1)
            Try-Recover 'formatted, search in the tables only' $img @()
            Try-Recover 'formatted, thorough search' $img @('content')
            continue
        }
        Say (& $Python "$here\recovery-test.py" delete $m $state 2>&1)
        Flush
        if ($case -in 'trim', 'shadow') {
            Optimize-Volume -Path (mountvol $m /L | Select-Object -First 1).Trim() -ReTrim -ErrorAction SilentlyContinue
            Start-Sleep 3
            Try-Recover 'directly from the mounted volume' $m @()
        }
        if ($case -eq 'shadow') {
            Say '--- with shadow copies'; Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue
            Say (& $Cli recover $m $out 2>&1); Say (& $Python "$here\recovery-test.py" compare $out $state 2>&1)
        }
        if ($case -in 'trim', 'shadow') { }
        else {
            Say (& $Python "$here\recovery-test.py" image $m $img 2>&1)
            Try-Recover 'hard disk or flash drive, right after deleting' $img @()
            Try-Recover 'the same with the search by content' $img @('content')
            Say (& $Python "$here\recovery-test.py" reuse $m $state 2>&1)
            Flush
            Say (& $Python "$here\recovery-test.py" image $m $img 2>&1)
            Try-Recover 'after new files were written' $img @('content')
        }
    }
    finally { if ($env:VOLT_KEEP_IMAGE) { Copy-Item "$base\$case.img" "$env:TEMP\volt-rec-keep.img" -ErrorAction SilentlyContinue; Copy-Item $state "$env:TEMP\volt-rec-keep.json" }; Run-DiskScript @("select vdisk file=`"$file`"", 'detach vdisk') }
}
Start-Sleep 2
Remove-Item $base -Recurse -Force -ErrorAction SilentlyContinue
Say "cleaned: $(-not (Test-Path $base))"
