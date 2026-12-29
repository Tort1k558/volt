# "Neither your user name nor serial numbers get into the report": makes a real one and looks for everything that would tell whose PC it is.
# Asks Windows for exactly those secrets, so it runs on the servers of GitHub only. Ends with "0 wrong".
param([Parameter(Mandatory)][string]$Volt)
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'Runs on the servers of GitHub only.' }
$ErrorActionPreference = 'Continue'; $env:VOLT_NO_ELEVATE = '1'; $secret = @{}
function Hide($what, $values) { foreach ($v in $values) { $v = "$v".Trim(); if ($v.Length -ge 5 -and $v -notmatch '^(0+|None|Default string|To be filled.*|Not Specified|System Serial Number)$') { $secret[$v] = $what } } }
Hide 'account' $env:USERNAME; Hide 'PC name' $env:COMPUTERNAME; Hide 'account number' (Get-CimInstance Win32_UserAccount -Filter 'LocalAccount=TRUE').SID
Hide 'serial of the board' (Get-CimInstance Win32_BaseBoard).SerialNumber; Hide 'serial of the BIOS' (Get-CimInstance Win32_BIOS).SerialNumber; Hide 'number of the PC' (Get-CimInstance Win32_ComputerSystemProduct).UUID, (Get-CimInstance Win32_ComputerSystemProduct).IdentifyingNumber
Hide 'serial of a drive' (Get-CimInstance Win32_DiskDrive).SerialNumber; Hide 'serial of a drive' (Get-PhysicalDisk).SerialNumber; Hide 'number of a volume' (Get-CimInstance Win32_LogicalDisk).VolumeSerialNumber; Hide 'serial of memory' (Get-CimInstance Win32_PhysicalMemory).SerialNumber
Hide 'network address' (Get-CimInstance Win32_NetworkAdapter | Where-Object MACAddress).MACAddress; Hide 'network address' ((Get-CimInstance Win32_NetworkAdapter | Where-Object MACAddress).MACAddress -replace ':', '-'); Hide 'internet address' (Get-NetIPAddress | Where-Object { $_.IPAddress -notmatch '^(127\.|::1)' }).IPAddress; Hide 'number of Windows' (Get-CimInstance Win32_OperatingSystem).SerialNumber
"looks for $($secret.Count) secrets: $(($secret.Values | Group-Object | ForEach-Object { "$($_.Name) $($_.Count)" }) -join ', ')"
$p = Start-Process $Volt -ArgumentList '--report=C:\report.html' -PassThru; $null = $p.Handle; if (-not $p.WaitForExit(240000)) { $p.Kill(); 'WRONG: the report did not end' }
$wrong = 0; if (-not (Test-Path C:\report.html)) { 'WRONG: no report'; '1 wrong'; return }; $t = [Net.WebUtility]::HtmlDecode([IO.File]::ReadAllText('C:\report.html')); "report of $($t.Length) characters, $(([regex]::Matches($t, '<h2|<summary')).Count) sections, $(([regex]::Matches($t, [string][char]0x2022 * 3)).Count) places cut out"
if ($t.Length -lt 5000) { $wrong++; 'WRONG: the report is nearly empty' }
foreach ($s in $secret.Keys) { $at = $t.IndexOf($s, [StringComparison]::OrdinalIgnoreCase); if ($at -ge 0) { $wrong++; "WRONG: $($secret[$s]) in: ...$(($t.Substring([Math]::Max(0, $at - 60), [Math]::Min(60, $at)) -replace '\s+', ' '))[HERE]" } }
foreach ($m in [regex]::Matches($t, 'S-1-5-21-[\d-]+|(?<![0-9A-Fa-f:-])([0-9A-Fa-f]{2}[:-]){5}[0-9A-Fa-f]{2}(?![0-9A-Fa-f:-])')) { $wrong++; "WRONG: looks like a number of an account or a network card, $($m.Length) characters" }
"$wrong wrong"
