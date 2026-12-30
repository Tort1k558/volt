# The size check of a stick when the stick is pulled out, the PC sleeps or Volt is ended in the middle: an honest stick must never be
# called forged, and nothing may stay on it. Then the numbers of Drive speed next to those of DiskSpd, the engine of CrystalDiskMark.
# Attaches virtual disks, so it runs on the servers of GitHub only. -Library: folder with Volt.Windows.dll and Volt.Bench.dll.
param([Parameter(Mandatory)][string]$Library, [switch]$Speed)
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This attaches disks and runs on the servers of GitHub only.' }
$work = 'C:\t\volt-stick'; New-Item -ItemType Directory $work -Force | Out-Null; $disk = "$work\stick.vhd"; $script:bad = 0
function Part([string[]]$lines) { $lines | Set-Content "$work\dp.txt" -Encoding ascii; diskpart.exe /s "$work\dp.txt" | Out-Null }
$packages = (Get-Content "$PSScriptRoot\..\..\Directory.Packages.props") -join "`n"
function Package($name) { $v = [regex]::Match($packages, "Include=`"$([regex]::Escape($name))`" Version=`"([^`"]+)`"").Groups[1].Value; "<PackageReference Include=`"$name`" Version=`"$v`"/>" }
$references = 'Volt.Windows', 'Volt.Core', 'Volt.Bench' | ForEach-Object { "<Reference Include=`"$_`"><HintPath>$Library\$_.dll</HintPath></Reference>" }
"<Project Sdk=`"Microsoft.NET.Sdk`"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0-windows</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup><ItemGroup>$references$(Package 'System.Management')</ItemGroup></Project>" | Set-Content "$work\k.csproj" -Encoding utf8
Copy-Item "$PSScriptRoot\stick-pull.cs.txt" "$work\Program.cs"
$b = dotnet build "$work\k.csproj" -c Release -v q --nologo 2>&1; if ($LASTEXITCODE) { $b | Select-String ' error ' | Select-Object -Unique -First 8 | ForEach-Object Line; exit 1 }
$exe = (Get-ChildItem "$work\bin" -Recurse -Filter k.exe | Select-Object -First 1).FullName
foreach ($system in 'exfat', 'fat32') {
    foreach ($when in 'never', 'writing', 'between', 'reading', 'sleep', 'hold') {
        Remove-Item $disk -ErrorAction SilentlyContinue
        Part "create vdisk file=`"$disk`" maximum=6000 type=expandable", 'attach vdisk', 'create partition primary', "format fs=$system quick label=voltstick", 'assign letter=V'
        Start-Sleep 2; $free = (New-Object IO.DriveInfo 'V:\').AvailableFreeSpace
        if ($when -eq 'hold') {
            # Volt is ended by the Task Manager in the middle.
            $p = Start-Process $exe -ArgumentList 'check', 'V:\', $disk, $when -PassThru -WindowStyle Hidden -RedirectStandardOutput "$work\out.txt"
            foreach ($i in 1..60) { Start-Sleep 1; if (Select-String "$work\out.txt" -Pattern HOLDING -Quiet) { break } }
            Stop-Process -Id $p.Id -Force; Start-Sleep 12; $answer = 'ANSWER hold: ended'
        }
        else { $answer = & $exe check 'V:\' $disk $when 2>&1 | ForEach-Object { "$_" } | Select-Object -Last 1 }
        Part "select vdisk file=`"$disk`"", 'attach vdisk'; Start-Sleep 3
        $left = @(Get-ChildItem 'V:\VoltCapacityTest' -Force -ErrorAction SilentlyContinue); $lost = $free - (New-Object IO.DriveInfo 'V:\').AvailableFreeSpace
        $wrong = ($when -ne 'never' -and $answer -match ': (ok|forged|broken),') -or ($when -eq 'never' -and $answer -notmatch ': ok,')
        if ($wrong) { $script:bad++ }
        # What is left is offered for deletion; afterwards all of the room must be there again.
        $cleaned = & $exe clean 'V:\'; $still = $free - (New-Object IO.DriveInfo 'V:\').AvailableFreeSpace
        if ($still -gt 1MB -or (Test-Path 'V:\VoltCapacityTest')) { $wrong = $true; $cleaned += ', BUT NOT ALL' }
        if ($wrong -and $cleaned -match 'NOT ALL') { $script:bad++ }
        "$(if ($wrong) { 'WRONG' } else { 'ok   ' }) $system $answer; left behind: folder $(Test-Path 'V:\VoltCapacityTest'), $($left.Count) files, $([int]($lost / 1MB)) MB missing; $cleaned"
        Part "select vdisk file=`"$disk`"", 'detach vdisk'
    }
}
Remove-Item $disk -ErrorAction SilentlyContinue
# A large copy, on the drive of the server and on sticks with their file systems.
New-Item -ItemType Directory "$work\l" -Force | Out-Null; & $exe long "$work\l" 12000
foreach ($system in 'exfat', 'fat32') {
    Part "create vdisk file=`"$disk`" maximum=9000 type=expandable", 'attach vdisk', 'create partition primary', "format fs=$system quick label=voltstick", 'assign letter=V'; Start-Sleep 2
    "$system"; & $exe long 'V:\x' 4088; "left: $(@(Get-ChildItem 'V:\x' -Force).Count) files"
    Part "select vdisk file=`"$disk`"", 'detach vdisk'; Remove-Item $disk
}
if ($Speed) {
    Invoke-WebRequest 'https://github.com/microsoft/diskspd/releases/download/v2.2/DiskSpd.ZIP' -OutFile "$work\d.zip" -UseBasicParsing; Expand-Archive "$work\d.zip" "$work\d" -Force
    $spd = "$work\d\amd64\diskspd.exe"; $folder = "$work\s"; New-Item -ItemType Directory $folder -Force | Out-Null
    foreach ($round in 1, 2) {
        & $exe speed $folder
        foreach ($p in @(@('SEQ1M Q8T1', '-b1M', '-o8', '-s1M'), @('SEQ1M Q1T1', '-b1M', '-o1', '-s1M'), @('RND4K Q32T1', '-b4K', '-o32', '-r'), @('RND4K Q1T1', '-b4K', '-o1', '-r'))) {
            $best = foreach ($w in 0, 100) {
                (1..3 | ForEach-Object { [xml]$x = & $spd $p[1] $p[2] $p[3] -t1 -W0 -d3 -Sh -Z1M -c1G "-w$w" -Rxml "$folder\t.dat"; $t = $x.Results.TimeSpan; [double]($t.Thread.Target | Measure-Object BytesCount -Sum).Sum / [double]$t.TestTimeSeconds / 1e6 } | Measure-Object -Maximum).Maximum }
            "SPD  $($p[0]): $($best[0].ToString('0.0')) / $($best[1].ToString('0.0'))"
        }
    }
}
"$script:bad wrong"
