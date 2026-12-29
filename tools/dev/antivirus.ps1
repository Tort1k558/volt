# Does Microsoft Defender take a released Volt for something bad? The zip as people download it, unpacked, and running.
# Changes the settings of Defender, so it runs on the servers of GitHub only. Ends with "0 wrong".
param([Parameter(Mandatory)][string]$Version)
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This changes the settings of Defender and runs on the servers of GitHub only.' }
$ErrorActionPreference = 'Continue'; $ProgressPreference = 'SilentlyContinue'; $wrong = 0; New-Item -ItemType Directory C:\av, C:\logs -Force | Out-Null
$tool = (Get-ChildItem 'C:\ProgramData\Microsoft\Windows Defender\Platform\*\MpCmdRun.exe' -ErrorAction SilentlyContinue | Select-Object -Last 1).FullName; if (-not $tool) { $tool = 'C:\Program Files\Windows Defender\MpCmdRun.exe' }
# Not "Mp": that is the short name of Move-ItemProperty, and nothing was scanned at all.
function Defend($line, $seconds = 240) {
    $p = Start-Process $tool -ArgumentList $line -PassThru -NoNewWindow -RedirectStandardOutput C:\logs\o.txt; $null = $p.Handle
    if (-not $p.WaitForExit($seconds * 1000)) { $p.Kill(); 'did not end'; return }; Start-Sleep 1; (Get-Content C:\logs\o.txt) -join "`n"
}
foreach ($x in (Get-MpPreference).ExclusionPath) { if ($x) { Remove-MpPreference -ExclusionPath $x } } # the servers leave all drives out
Set-MpPreference -DisableRealtimeMonitoring $false -PUAProtection Enabled -SubmitSamplesConsent NeverSend; $null = Defend '-SignatureUpdate -MMPC'; Start-Sleep 5
$s = Get-MpComputerStatus; "Defender with signatures of $($s.AntivirusSignatureLastUpdated), real time $($s.RealTimeProtectionEnabled)"; if (-not $s.RealTimeProtectionEnabled) { $wrong++; 'WRONG: the protection is off' }
# A scanner that finds nothing proves nothing: the harmless test file of all makers of antivirus programs has to be found.
$t = 'X5O!P%@AP[4\PZX54(P^)7CC)7}$' + 'EICAR-STANDARD-ANTIVIRUS-TEST-FILE!$H+H*'; try { [IO.File]::WriteAllText('C:\av\eicar.com', $t) } catch { }
$o = Defend '-Scan -ScanType 3 -File C:\av -DisableRemediation'; Start-Sleep 5; $found = $o -match 'EICAR' -or @(Get-MpThreat | Where-Object ThreatName -match 'EICAR').Count; "test file found: $([bool]$found)"; if (-not $found) { $wrong++; 'WRONG: the test file was not found' }; Remove-Item C:\av\eicar.com -Force -ErrorAction SilentlyContinue
$n = "Volt-$Version-win-x64.zip"; Invoke-WebRequest "https://github.com/Tort1k558/volt/releases/download/v$Version/$n" -OutFile C:\av\v.zip -UseBasicParsing; Set-Content C:\av\v.zip -Stream Zone.Identifier -Value "[ZoneTransfer]`r`nZoneId=3"
$o = Defend '-Scan -ScanType 3 -File C:\av\v.zip -DisableRemediation'; if ($o -match 'found no threats') { "$n`: no threats" } else { $wrong++; "WRONG: $n`: $o" }
Expand-Archive C:\av\v.zip C:\av\x; $files = @(Get-ChildItem C:\av\x -Recurse -File).Count; $o = Defend '-Scan -ScanType 3 -File C:\av\x -DisableRemediation'; if ($o -match 'found no threats') { "unpacked, $files files: no threats" } else { $wrong++; "WRONG: unpacked: $o" }
$exe = (Get-ChildItem C:\av\x -Recurse -Filter Volt.exe | Select-Object -First 1).FullName; $env:VOLT_NO_ELEVATE = '1'; $p = Start-Process $exe -ArgumentList '--snapshot=C:\shots', '--snapshot-pages=overview,health,sensors,disks,recovery', '--snapshot-wait=6000' -PassThru; $null = $p.Handle; if (-not $p.WaitForExit(200000)) { $p.Kill() }
$shots = @(Get-ChildItem C:\shots -Filter *.png -ErrorAction SilentlyContinue).Count; $left = @(Get-ChildItem C:\av\x -Recurse -File).Count; "ran under protection: $shots of 5 pages, $left of $files files left"; if ($shots -ne 5 -or $left -lt $files) { $wrong++; 'WRONG: something was stopped or removed' }
Get-MpThreat | Where-Object ThreatName -notmatch 'EICAR' | ForEach-Object { $wrong++; "WRONG: noted $($_.ThreatName) $($_.Resources -join ' ')" }
"$wrong wrong"
