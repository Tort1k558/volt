# The searched drive is pulled out while found files are being saved. Whatever has been saved must be right: a file full of zeros
# that counts as done is lost for good. Detaches a virtual disk; runs on the servers of GitHub only.
param([Parameter(Mandatory)][string]$Cli, [string]$Title = 'now', [int]$Rounds = 5)
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This attaches disks and runs on the servers of GitHub only.' }
$base = "C:\t\volt-pull-$Title"; New-Item -ItemType Directory $base -Force | Out-Null; $bad = 0; $file = "$base\d.vhd"; $out = "$base\out"
function Run-DiskScript([string[]]$lines) { $lines | Set-Content "$base\dp.txt" -Encoding ascii; $o = diskpart.exe /s "$base\dp.txt"; if ($LASTEXITCODE) { "diskpart failed: $($o -join ' ')" } }
Run-DiskScript "create vdisk file=`"$file`" maximum=3000 type=fixed", 'attach vdisk', 'create partition primary', 'format fs=ntfs quick label=voltpull', 'assign letter=V'
$sha = [Security.Cryptography.SHA256]::Create(); $right = @{}; $r = New-Object Random 11; $b = New-Object byte[] 200000
1..3000 | ForEach-Object { $r.NextBytes($b); [IO.File]::WriteAllBytes("V:\file $_.bin", $b); $right["file $_.bin"] = [Convert]::ToBase64String($sha.ComputeHash($b)) }
Write-VolumeCache V -ErrorAction SilentlyContinue; Remove-Item 'V:\file *.bin'; Write-VolumeCache V -ErrorAction SilentlyContinue; Start-Sleep 2
function Compare-Saved { $good = 0; $wrong = @(); foreach ($f in Get-ChildItem "$out\files" -Recurse -File -Filter 'file *.bin' -ErrorAction SilentlyContinue) { if ([Convert]::ToBase64String($sha.ComputeHash([IO.File]::ReadAllBytes($f.FullName))) -eq $right[$f.Name]) { $good++ } else { $wrong += $f.Name } }; , @($good, $wrong) }
# Without any trouble first: what cannot be saved right even then does not count.
& $Cli recover V:\ $out noshadow | Where-Object { $_ -match '^saved' }; $all = Compare-Saved; "undisturbed: right $($all[0]), other content $($all[1].Count)"; $known = $all[1]
if ($all[0] -lt 2500) { 'WRONG too few files came back even without trouble'; $bad++ }
foreach ($n in 1..$Rounds) {
    cmd /c rmdir /s /q "$out" 2>$null
    $p = Start-Process $Cli -ArgumentList 'recover', 'V:\', "`"$out`"", 'noshadow' -PassThru -NoNewWindow -RedirectStandardOutput "$base\o.txt" -RedirectStandardError "$base\e.txt"; $null = $p.Handle
    for ($i = 0; $i -lt 3000 -and -not $p.HasExited; $i++) { if ([IO.Directory]::Exists("$out\files") -and [IO.Directory]::GetFiles("$out\files").Length -gt 150 * $n) { break }; Start-Sleep -Milliseconds 10 }
    Run-DiskScript "select vdisk file=`"$file`"", 'detach vdisk'
    if (-not $p.WaitForExit(90000)) { $p.Kill(); 'WRONG it did not end'; $bad++ }
    $said = "$(Get-Content "$base\o.txt" | Where-Object { $_ -match '^saved' }) $(Get-Content "$base\e.txt")"; $c = Compare-Saved; $wrong = @($c[1] | Where-Object { $known -notcontains $_ })
    "PULL ${Title} ${n}: right $($c[0]), wrong $($wrong.Count); $said"
    if ($wrong.Count) { "WRONG $($wrong.Count) files hold something else than before"; $bad++ }
    if ($c[0] -lt 100 -or $c[0] -gt 2900) { "NOTE pulled out too early or too late" }
    Run-DiskScript "select vdisk file=`"$file`"", 'attach vdisk'; Start-Sleep 3
    if (-not (Test-Path V:\)) { Run-DiskScript "select vdisk file=`"$file`"", 'select partition 1', 'assign letter=V'; Start-Sleep 2 }
}
Run-DiskScript "select vdisk file=`"$file`"", 'detach vdisk'; Start-Sleep 1; cmd /c rmdir /s /q "$base" 2>$null
"$bad wrong"