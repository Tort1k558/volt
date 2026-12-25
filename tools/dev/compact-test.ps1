# Compacting a virtual disk is cancelled, or Volt is killed in the middle: is every file on it still right? Uses its own disk.
# Runs on the servers of GitHub only. -Library: folder with Volt.Windows.dll.
param([Parameter(Mandatory)][string]$Library)
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This attaches disks and runs on the servers of GitHub only.' }
$place = if ((Get-PSDrive D -ErrorAction SilentlyContinue).Free -gt (Get-PSDrive C).Free) { 'D:' } else { 'C:' }
$work = "$place\t\volt-compact"; New-Item -ItemType Directory $work, "$work\p" -Force | Out-Null; $base = "$work\base.vhdx"; $disk = "$work\d.vhdx"; $bad = 0
function Run-DiskScript([string[]]$lines) { $lines | Set-Content "$work\dp.txt" -Encoding ascii; $o = diskpart.exe /s "$work\dp.txt"; if ($LASTEXITCODE) { "diskpart failed: $($o -join ' ')" } }
"<Project Sdk=`"Microsoft.NET.Sdk`"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0-windows</TargetFramework><ImplicitUsings>enable</ImplicitUsings></PropertyGroup><ItemGroup><Reference Include=`"Volt.Windows`"><HintPath>$Library\Volt.Windows.dll</HintPath></Reference></ItemGroup></Project>" | Set-Content "$work\p\c.csproj" -Encoding utf8
@"
double at = args.Length > 1 ? double.Parse(args[1]) / 100 : 2; using var stop = new CancellationTokenSource(); var w = System.Diagnostics.Stopwatch.StartNew(); int calls = 0; double last = 0;
try { long freed = Volt.Windows.Space.VirtualDisk.Compact(args[0], stop.Token, p => { calls++; last = p; Console.WriteLine("P " + (int)(p * 100)); if (p >= at) stop.Cancel(); }); Console.WriteLine("freed " + (freed >> 20) + " MB in " + w.Elapsed.TotalSeconds.ToString("0.0") + " s, progress told " + calls + " times"); }
catch (OperationCanceledException) { Console.WriteLine("cancelled at " + (int)(last * 100) + " % after " + w.Elapsed.TotalSeconds.ToString("0.0") + " s"); }
"@ | Set-Content "$work\p\Program.cs" -Encoding utf8
$b = dotnet build "$work\p\c.csproj" -c Release -v q --nologo 2>&1; if ($LASTEXITCODE) { $b | Select-String ' error ' | Select-Object -First 5; exit 1 }; $exe = (Get-ChildItem "$work\p\bin" -Recurse -Filter c.exe | Select-Object -First 1).FullName
Run-DiskScript "create vdisk file=`"$base`" maximum=20000 type=expandable", 'attach vdisk', 'create partition primary', 'format fs=ntfs quick label=voltcompact', 'assign letter=V'
$sha = [Security.Cryptography.SHA256]::Create(); $right = @{}; $r = New-Object Random 2; # Windows gives back whole blocks of 32 MB only, so whole stretches are deleted.
 $data = New-Object byte[] (5MB)
1..1000 | ForEach-Object { $r.NextBytes($data); [IO.File]::WriteAllBytes("V:\file $_.bin", $data); if ($_ % 200 -lt 25 -or $_ -gt 975) { $right["file $_.bin"] = [Convert]::ToBase64String($sha.ComputeHash($data)) } }
Get-ChildItem V:\ -Filter '*.bin' | Where-Object { -not $right[$_.Name] } | Remove-Item; Write-VolumeCache V; Optimize-Volume V -ReTrim; Run-DiskScript "select vdisk file=`"$base`"", 'detach vdisk'; Start-Sleep 2
"file of $([int]((Get-Item $base).Length / 1MB)) MB with $($right.Count) files of 5 MB in it"
function Look { Run-DiskScript "select vdisk file=`"$disk`"", 'attach vdisk'; Start-Sleep 2; if (-not (Test-Path V:\)) { Run-DiskScript "select vdisk file=`"$disk`"", 'select partition 1', 'assign letter=V'; Start-Sleep 1 }
    $good = 0; foreach ($n in $right.Keys) { if ((Test-Path "V:\$n") -and [Convert]::ToBase64String($sha.ComputeHash([IO.File]::ReadAllBytes("V:\$n"))) -eq $right[$n]) { $good++ } }; $null = chkdsk V: 2>&1; $c = $LASTEXITCODE
    Run-DiskScript "select vdisk file=`"$disk`"", 'detach vdisk'; Start-Sleep 1; "$good files right, chkdsk $c, file $([int]((Get-Item $disk).Length / 1MB)) MB" }
foreach ($case in 'whole', 'cancel 30', 'cancel 70', 'kill 10', 'kill 40', 'kill 60', 'kill 90') {
    Copy-Item $base $disk -Force; $kind, $at = $case -split ' '
    if ($kind -ne 'kill') { $said = & $exe $disk $(if ($at) { $at }) | Where-Object { $_ -notmatch '^P ' } }
    else {
        $p = Start-Process $exe -ArgumentList "`"$disk`"" -PassThru -NoNewWindow -RedirectStandardOutput "$work\o.txt"; $null = $p.Handle; $seen = 0
        while (-not $p.HasExited) { $l = Get-Content "$work\o.txt" -Tail 1 -ErrorAction SilentlyContinue; if ($l -match '^P (\d+)') { $seen = [int]$Matches[1] }; if ($seen -ge [int]$at) { $p.Kill(); break }; Start-Sleep -Milliseconds 20 }
        $p.WaitForExit(); $said = "killed at $seen %"; Start-Sleep 2
    }
    $state = Look; $again = ''; if ($case -ne 'whole') { $again = "; again: $((& $exe $disk | Where-Object { $_ -notmatch '^P ' })), $(Look)" }
    if ($case -eq 'whole' -and (Get-Item $disk).Length -gt 0.5 * (Get-Item $base).Length) { 'WRONG hardly anything was freed'; $bad++ }
    $wrong = @([regex]::Matches("$state$again", '(\d+) files right, chkdsk (\d+)') | Where-Object { [int]$_.Groups[1].Value -ne $right.Count -or $_.Groups[2].Value -ne '0' }).Count; if ($wrong) { $bad++ }
    "$(if ($wrong) { 'WRONG' } else { 'ok   ' }) ${case}: $said; $state$again"
}
cmd /c rmdir /s /q "$work" 2>$null
"$bad wrong"