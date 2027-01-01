# One start of Windows: writes down what Windows has measured about it, prepares the next case and restarts.
# Runs at every sign-in inside the virtual machine of start-trial.sh, never on a real PC.
$ErrorActionPreference = 'Continue'
$log = 'Microsoft-Windows-Diagnostics-Performance/Operational'
$share = '\\host.lan\Data'
$run = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run'
if ((Get-CimInstance Win32_ComputerSystem).Manufacturer -notmatch 'QEMU|KVM|dockur|Bochs|Red Hat' -and -not (Test-Path C:\OEM)) { exit 1 }

# The case of a line is what is set up BEFORE that start.
$cases = @('settle', 'settle', 'settle', 'base', 'base', 'base', 'heavy', 'heavy', 'heavy', 'base', 'many', 'many', 'many', 'sleeper', 'sleeper',
    'service', 'service', 'base', 'diskprog', 'diskprog', 'stop', 'stop', 'base', 'slowdisk', 'slowdisk', 'slowdisk', 'base', 'heavyslow', 'heavyslow', 'base')
$file = 'C:\trial\at.txt'
$at = if (Test-Path $file) { [int](Get-Content $file) } else { 0 }
$boot = (Get-CimInstance Win32_OperatingSystem).LastBootUpTime.ToUniversalTime()

function Clear-Case {
    Get-Item $run | Select-Object -ExpandProperty Property | Where-Object { $_ -like 'Trial*' } | ForEach-Object { Remove-ItemProperty $run $_ }
    if (Get-Service VoltWait -ErrorAction SilentlyContinue) { sc.exe config VoltWait start= disabled | Out-Null; sc.exe delete VoltWait | Out-Null }
}
function Set-Case($name) {
    Clear-Case
    foreach ($n in 1..12) { Copy-Item C:\trial\load.exe "C:\trial\small$n.exe" -Force }
    Copy-Item C:\trial\load.exe C:\trial\heavy.exe -Force; Copy-Item C:\trial\load.exe C:\trial\sleeper.exe -Force; Copy-Item C:\trial\load.exe C:\trial\reader.exe -Force
    switch -Regex ($name) {
        '^heavy' { Set-ItemProperty $run TrialHeavy 'C:\trial\heavy.exe cpu 30 2' }
        'many' { foreach ($n in 1..12) { Set-ItemProperty $run "TrialSmall$n" "C:\trial\small$n.exe cpu 3" } }
        'sleeper' { Set-ItemProperty $run TrialSleeper 'C:\trial\sleeper.exe sleep 60' }
        'diskprog' { Set-ItemProperty $run TrialReader 'C:\trial\reader.exe disk 3000' }
        'service' { sc.exe create VoltWait binPath= 'C:\trial\wait.exe 40 0' start= auto DisplayName= 'Trial Service' | Out-Null }
        'stop' { sc.exe create VoltWait binPath= 'C:\trial\wait.exe 0 40' start= auto DisplayName= 'Trial Service' | Out-Null }
    }
    # The disk is made slow from outside.
    Set-Content "$share\want.txt" $(if ($name -match 'slow') { 'slow' } else { 'fast' })
}

foreach ($i in 1..60) { if (Test-Path $share) { break }; Start-Sleep 2 }
if (-not (Test-Path C:\trial\big.bin)) { $f = [IO.File]::Create('C:\trial\big.bin'); $b = New-Object byte[] (1MB); (New-Object Random 1).NextBytes($b); foreach ($i in 1..3000) { $f.Write($b, 0, $b.Length) }; $f.Close() }

# An own measurement beside that of Windows: when has the processor come to rest after this start?
$rest = -1; $quiet = 0
foreach ($i in 1..200) {
    $busy = (Get-CimInstance Win32_PerfFormattedData_PerfOS_Processor -Filter "Name='_Total'").PercentProcessorTime
    if ($busy -lt 20) { $quiet++ } else { $quiet = 0 }
    if ($quiet -ge 8) { $rest = [int]((Get-Date).ToUniversalTime() - $boot).TotalSeconds; break }
    Start-Sleep 1
}
# Windows writes its record a good minute after the sign-in.
$record = $null
foreach ($i in 1..50) {
    $record = Get-WinEvent -FilterHashtable @{ LogName = $log; Id = 100; StartTime = $boot.ToLocalTime() } -MaxEvents 1 -ErrorAction SilentlyContinue
    if ($record) { Start-Sleep 15; break }
    Start-Sleep 6
}
$name = if ($at -lt $cases.Count) { $cases[$at] } else { 'end' }
$out = "$share\{0:00}-$name" -f $at
New-Item -ItemType Directory $out -Force | Out-Null
$events = Get-WinEvent -FilterHashtable @{ LogName = $log; StartTime = $boot.AddMinutes(-4).ToLocalTime() } -ErrorAction SilentlyContinue
"<Events>" + (($events | ForEach-Object { $_.ToXml() }) -join "`n") + "</Events>" | Set-Content "$out\events.xml" -Encoding UTF8
Get-ChildItem C:\Windows\System32\WDI\LogFiles\StartupInfo -Filter *.xml -ErrorAction SilentlyContinue | Where-Object { $_.LastWriteTimeUtc -gt $boot } | Copy-Item -Destination $out
$kind = (Get-WinEvent -FilterHashtable @{ LogName = 'System'; ProviderName = 'Microsoft-Windows-Kernel-Boot'; Id = 27; StartTime = $boot.AddMinutes(-2).ToLocalTime() } -MaxEvents 1 -ErrorAction SilentlyContinue).Properties[0].Value
$down = Get-ItemPropertyValue 'HKLM:\SYSTEM\CurrentControlSet\Control\Windows' ShutdownTime -ErrorAction SilentlyContinue
"case $name; boot $($boot.ToString('o')); rest after $rest s; kind $kind; firmware $(Get-ItemPropertyValue 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Power' FwPOSTTime -ErrorAction SilentlyContinue); record $([bool]$record); asked to shut down $(Get-Content C:\trial\down.txt -ErrorAction SilentlyContinue)" | Set-Content "$out\notes.txt"
if ($at -eq 0) { Copy-Item C:\trial\csc.log $share -ErrorAction SilentlyContinue; (Get-CimInstance Win32_OperatingSystem).Caption | Set-Content "$share\windows.txt" }

$at++
Set-Content $file $at
if ($at -ge $cases.Count) { Clear-Case; Set-Content "$share\done.txt" 'done'; exit }
Set-Case $cases[$at]
Start-Sleep 5
(Get-Date).ToUniversalTime().ToString('o') | Set-Content C:\trial\down.txt
shutdown.exe /r /t 0
