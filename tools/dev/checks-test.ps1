# Is what "All checks" says true? Faults are made for real, one at a time, and the words of Volt are compared with the truth; first of all on
# the server as it is, where nothing is wrong. CHANGES WINDOWS, so it runs on the disposable servers of GitHub only.
# Not made here: heat, batteries, monitors, drives that fail, modules of memory. Those rules are tested with made-up data.
# -Volt: folders with a published Volt, older ones too. -Cases: names separated by commas, empty = all.
param([Parameter(Mandatory)][string[]]$Volt, [string]$Cases = '')
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This changes Windows and runs on the servers of GitHub only.' }
$ErrorActionPreference = 'Continue'; $work = 'C:\t\volt-checks'; New-Item -ItemType Directory "$work\ask" -Force | Out-Null; $askers = @()
Copy-Item "$PSScriptRoot\checks\ask.cs.txt" "$work\ask\Program.cs"
$rid = if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64') { 'win-arm64' } else { 'win-x64' }
foreach ($v in $Volt) {
    $refs = ('Volt', 'Volt.Core', 'Volt.Windows', 'Volt.Storage' | ForEach-Object { "<Reference Include=`"$_`"><HintPath>$v\$_.dll</HintPath></Reference>" }) -join ''; $to = "$work\ask-$(Split-Path $v -Leaf)"
    "<Project Sdk=`"Microsoft.NET.Sdk`"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0-windows</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><UseWPF>true</UseWPF><RuntimeIdentifier>$rid</RuntimeIdentifier><SelfContained>false</SelfContained></PropertyGroup><ItemGroup>$refs</ItemGroup></Project>" | Set-Content "$work\ask\ask.csproj"
    Remove-Item "$work\ask\obj" -Recurse -Force -ErrorAction SilentlyContinue
    $b = dotnet build "$work\ask\ask.csproj" -c Release -v q --nologo -o $to -p:UseSharedCompilation=false -nodeReuse:false 2>&1; if ($LASTEXITCODE) { $b | Select-String ' error ' | Select-Object -Unique -First 8 | ForEach-Object Line; exit 1 }
    Get-ChildItem $v -Filter *.dll | Where-Object { -not (Test-Path "$to\$($_.Name)") -and $_.Name -match '^(Volt|Microsoft\.Diagnostics|Dia2Lib|TraceReloggerLib|System\.Management|System\.Diagnostics\.EventLog|LibreHardwareMonitor|Microsoft\.Data|SQLite|Vortice|SharpGen)' } | Copy-Item -Destination $to
    $askers += , @((Split-Path $v -Leaf), "$to\ask.exe")
}
$tool = $askers[-1][1]; $own = 'HKCU:\Software\Microsoft\GameBar'; $sm = 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management'; $wu = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired'
$plan = [regex]::Match("$(powercfg /getactivescheme)", '[0-9a-f-]{36}').Value
function Note($source, $id, $text) { powershell.exe -NoProfile -Command "[Diagnostics.EventLog]::WriteEvent('$source', (New-Object Diagnostics.EventInstance($id, 0, 'Error')), '$text')"; if (-not (Get-WinEvent -FilterHashtable @{ LogName = 'System'; ProviderName = $source; Id = $id } -MaxEvents 1 -ErrorAction SilentlyContinue)) { throw "the event $source $id did not get into the log: NOT MADE" } }
"$((Get-CimInstance Win32_OperatingSystem).Caption) $([Environment]::OSVersion.Version), $rid"
# ---- what is made, how it is undone, what has to be said, what must not be said ----
$all = [ordered]@{
    'nothing'     = { }, { }, 'HOME', '^(Warning|Problem) '
    'game-mode'   = { New-Item $own -Force | Out-Null; Set-ItemProperty $own AutoGameModeEnabled 0 }, { Remove-ItemProperty $own AutoGameModeEnabled }, 'gamemode\.off', ''
    'saver'       = { powercfg /duplicatescheme a1841308-3541-4fab-bc81-f71556f20b4a a1841308-3541-4fab-bc81-f71556f20b4a 2>&1 | Out-Null; powercfg /setactive a1841308-3541-4fab-bc81-f71556f20b4a }, { powercfg /setactive $plan }, 'Warning power\.saver', ''
    'full'        = { $free = (Get-PSDrive C).Free; fsutil file createnew C:\volt-fill.bin ($free - 6GB) | Out-Null }, { Remove-Item C:\volt-fill.bin -Force }, 'Warning disk\.lowSpace', ''
    'restart'     = { New-Item $wu -Force | Out-Null }, { Remove-Item $wu -Force }, 'reboot\.pending', 'No restart pending'
    'wiped-page'  = { Set-ItemProperty $sm ClearPageFileAtShutdown 1 }, { Set-ItemProperty $sm ClearPageFileAtShutdown 0 }, 'shutdown\.pagefile', ''
    'crashing'    = { Copy-Item (Split-Path $tool) "$work\flaky" -Recurse -Force; Rename-Item "$work\flaky\ask.exe" 'flaky.exe' -ErrorAction SilentlyContinue; 1..12 | ForEach-Object { $p = Start-Process "$work\flaky\flaky.exe" crash -PassThru -WindowStyle Hidden; $p.WaitForExit(20000) | Out-Null }; Start-Sleep 5 }, { }, 'crash\.program \| flaky', ''
    'awake'       = { Copy-Item (Split-Path $tool) "$work\player" -Recurse -Force; Rename-Item "$work\player\ask.exe" 'player.exe' -ErrorAction SilentlyContinue; $script:p = Start-Process "$work\player\player.exe" 'awake 400' -PassThru -WindowStyle Hidden; Start-Sleep 2 }, { Stop-Process -Id $script:p.Id -Force -ErrorAction SilentlyContinue }, 'awake\.kept.*player', ''
    'spooler'     = { Set-Service Spooler -StartupType Automatic; Stop-Service Spooler -Force; while ([Environment]::TickCount64 -lt 11 * 60000) { Start-Sleep 10 } }, { Start-Service Spooler }, 'print\.stopped', ''
    'drive-error' = { 1..3 | ForEach-Object { Note 'disk' 7 '\Device\Harddisk0\DR0'; Start-Sleep 1 } }, { }, 'disk\.logged', ''
    'blue'        = { Note 'Microsoft-Windows-WER-SystemErrorReporting' 1001 '0x0000003b (0x00000000c0000005, 0xfffff80a10372773, 0xffff980bba516ae0, 0x0000000000000000)' }, { }, 'crash\.blue', 'No blue screens'
    # The one below deletes what the two above have written.
    'log-young'   = { wevtutil cl System; Start-Sleep 2 }, { }, 'No blue screens or sudden shutdowns since', 'No blue screens or sudden shutdowns lately'
    'log-off'     = { Set-Service EventLog -StartupType Disabled; 1..3 | ForEach-Object { if ((Get-Service EventLog).Status -ne 'Stopped') { net.exe stop EventLog /y 2>&1 | Out-Null; Start-Sleep 8 } }; "   event log: $((Get-Service EventLog).Status)" }, { Set-Service EventLog -StartupType Automatic; Start-Service EventLog }, '^NotChecked .*crashes', 'No blue screens'
    'wmi-off'     = { Set-Service winmgmt -StartupType Disabled; Stop-Service winmgmt -Force; Start-Sleep 3; "   WMI: $((Get-Service winmgmt).Status)" }, { Set-Service winmgmt -StartupType Automatic; Start-Service winmgmt }, '^HOME .*not checked: .*devices', 'No device problems|^HOME No problems found'
}
$wrong = @{}; $sum = @()
foreach ($case in $(if ($Cases) { $Cases.Split(',') } else { $all.Keys })) {
    $make, $back, $expected, $never = $all[$case]; "---- $case"
    try {
        & $make
        foreach ($a in $askers) {
            $o = @(& $a[1] 2>&1 | ForEach-Object { "$_" }); $said = @($o | Where-Object { $_ -match $expected }); $no = if ($never) { @($o | Where-Object { $_ -match $never }) } else { @() }
            $right = $said.Count -gt 0 -and $no.Count -eq 0; if (-not $right) { $wrong[$a[0]]++ }; $sum += "$case [$($a[0])] $(if ($right) { 'right' } else { 'WRONG' })"
            "$(if ($right) { 'RIGHT' } else { 'WRONG' }) [$($a[0])] $($said[0]) $(if ($no) { "!! $($no -join ' !! ')" })"
            $o | Where-Object { $_ -match '^(HOME|DEVICE|BROKEN)' -or $case -eq 'nothing' -or -not $right -or ($case -match '-off$' -and $_ -match '^(NotChecked|Ok)') } | ForEach-Object { "     $_" }
        }
    }
    catch { "   the trial itself failed: $($_.Exception.Message)" }
    finally { & $back; Start-Sleep 2 }
}
'#### in short'; $sum; foreach ($a in $askers) { "$($a[0]): $([int]$wrong[$a[0]]) wrong" }
