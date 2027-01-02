# Does Volt name the right cause of trouble with the internet? Each trouble is made for real or, where the line of a home is needed, with
# packets that are caught and answered as such a line would; then Volt's own words are compared with the truth.
# CHANGES THE NETWORK AND THE CLOCK, so it runs on the servers of GitHub only. Every change is undone by a scheduled task if this script dies.
# Cannot be made here: Wi-Fi, a metered connection that causes trouble, a cable of 100 Mbit/s. Those rules are tested with made-up data only.
# -Volt: folders with a published Volt, older ones too; each case is asked of all of them. -Cases: names separated by commas, empty = all.
param([Parameter(Mandatory)][string[]]$Volt, [string]$Cases = '')
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This changes the network and the clock and runs on the servers of GitHub only.' }
$ErrorActionPreference = 'Continue'; $work = 'C:\t\volt-internet'; New-Item -ItemType Directory "$work\net", "$work\ask" -Force | Out-Null
# ---- tools ----
function Build($name, $more, $to) {
    New-Item -ItemType Directory "$work\$name" -Force | Out-Null; Copy-Item "$PSScriptRoot\internet\$name.cs.txt" "$work\$name\Program.cs"
    "<Project Sdk=`"Microsoft.NET.Sdk`"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0-windows</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><AllowUnsafeBlocks>true</AllowUnsafeBlocks>$more</Project>" | Set-Content "$work\$name\$name.csproj" -Encoding utf8
    $b = dotnet build "$work\$name\$name.csproj" -c Release -v q --nologo -o $to -p:UseSharedCompilation=false -nodeReuse:false 2>&1; if ($LASTEXITCODE) { $b | Select-String ' error ' | Select-Object -Unique -First 8 | ForEach-Object Line | Out-Host; exit 1 }
}
Build 'net' '</PropertyGroup>' "$work\bin"
Invoke-WebRequest 'https://github.com/basil00/WinDivert/releases/download/v2.2.2/WinDivert-2.2.2-A.zip' -OutFile "$work\d.zip" -TimeoutSec 120; Expand-Archive "$work\d.zip" "$work\d" -Force
Copy-Item "$work\d\WinDivert-2.2.2-A\x64\WinDivert.dll", "$work\d\WinDivert-2.2.2-A\x64\WinDivert64.sys" "$work\bin"
$askers = @(); foreach ($v in $Volt) {
    $refs = ('Volt', 'Volt.Core', 'Volt.Windows' | ForEach-Object { "<Reference Include=`"$_`"><HintPath>$v\$_.dll</HintPath></Reference>" }) -join ''
    $to = "$work\ask-$(Split-Path $v -Leaf)"; Remove-Item "$work\ask\obj" -Recurse -Force -ErrorAction SilentlyContinue
    Build 'ask' "<UseWPF>true</UseWPF><RuntimeIdentifier>win-x64</RuntimeIdentifier><SelfContained>false</SelfContained></PropertyGroup><ItemGroup>$refs</ItemGroup>" $to
    Get-ChildItem $v -Filter *.dll | Where-Object { -not (Test-Path "$to\$($_.Name)") -and $_.Name -match '^(Volt|Microsoft\.Diagnostics|Dia2Lib|TraceReloggerLib|System\.Management|System\.Diagnostics\.EventLog|LibreHardwareMonitor|Microsoft\.Data|SQLite)' } | Copy-Item -Destination $to
    $askers += , @((Split-Path $v -Leaf), "$to\ask.exe")
}
# ---- this server ----
$route = Get-NetRoute -DestinationPrefix 0.0.0.0/0 | Sort-Object { $_.RouteMetric + $_.InterfaceMetric } | Select-Object -First 1
$card = Get-NetAdapter -InterfaceIndex $route.InterfaceIndex; $gate = $route.NextHop; $own = Get-NetIPAddress -InterfaceIndex $card.ifIndex -AddressFamily IPv4 | Select-Object -First 1
$server = (Get-DnsClientServerAddress -InterfaceIndex $card.ifIndex -AddressFamily IPv4).ServerAddresses[0]; $hosts = "$env:windir\System32\drivers\etc\hosts"; $internet = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings'
"card '$($card.Name)', gateway and name server as given by DHCP; $([Environment]::OSVersion.VersionString)"
Copy-Item $hosts "$work\hosts.before"
# The image of the server blocks a program itself (GoogleUpdate); what Volt says about that is true and would only blur the cases.
Get-NetFirewallRule -Direction Outbound -Action Block -Enabled True -ErrorAction SilentlyContinue | Disable-NetFirewallRule
# Puts everything back, whoever calls it: this script after each case, or Windows itself when this script has died.
@"
Get-Process net, cloudsync -ErrorAction SilentlyContinue | Where-Object Path -like '$work*' | Stop-Process -Force
Enable-NetAdapter -Name '$($card.Name)' -Confirm:`$false -ErrorAction SilentlyContinue
if ((Get-NetIPInterface -InterfaceAlias '$($card.Name)' -AddressFamily IPv4 -ErrorAction SilentlyContinue).Dhcp -ne 'Enabled') {
    Remove-NetRoute -InterfaceAlias '$($card.Name)' -DestinationPrefix 0.0.0.0/0 -Confirm:`$false -ErrorAction SilentlyContinue
    Get-NetIPAddress -InterfaceAlias '$($card.Name)' -AddressFamily IPv4 -ErrorAction SilentlyContinue | Remove-NetIPAddress -Confirm:`$false -ErrorAction SilentlyContinue
    Set-NetIPInterface -InterfaceAlias '$($card.Name)' -Dhcp Enabled; Set-DnsClientServerAddress -InterfaceAlias '$($card.Name)' -ResetServerAddresses; ipconfig /renew | Out-Null }
if (-not (Get-NetRoute -DestinationPrefix 0.0.0.0/0 -ErrorAction SilentlyContinue)) { ipconfig /renew | Out-Null }
Get-NetIPAddress -IPAddress 2001:db8::10 -ErrorAction SilentlyContinue | Remove-NetIPAddress -Confirm:`$false
Get-NetRoute -NextHop 2001:db8::1 -ErrorAction SilentlyContinue | Remove-NetRoute -Confirm:`$false
Copy-Item '$work\hosts.before' '$hosts' -Force
Remove-NetFirewallRule -DisplayName 'volt-trial' -ErrorAction SilentlyContinue
if (Get-Service 'WireGuardTunnel`$volttrial' -ErrorAction SilentlyContinue) { & 'C:\Program Files\WireGuard\wireguard.exe' /uninstalltunnelservice volttrial }
"@ | Set-Content "$work\back.ps1" -Encoding utf8
function Guard { schtasks /create /f /tn volt-trial /ru SYSTEM /rl HIGHEST /sc once /st (Get-Date).AddMinutes(5).ToString('HH:mm') /tr "powershell -NoProfile -ExecutionPolicy Bypass -File $work\back.ps1" | Out-Null }
function Run($name, $arguments) { $exe = "$work\bin\$name.exe"; if ($name -ne 'net') { Copy-Item "$work\bin\net.exe" $exe -Force }; $p = Start-Process $exe -ArgumentList "$arguments seconds=$(45 * $Volt.Count + 15)" -PassThru -WindowStyle Hidden -WorkingDirectory "$work\bin" -RedirectStandardOutput "$work\$name-$(Get-Random).txt"; $null = $p.Handle; Start-Sleep 2; if ($p.HasExited) { "   the trouble was not made: $name $arguments ended with $($p.ExitCode)" | Out-Host } }
# Through cmd: Windows PowerShell puts marks of its own before what it hands from one program to the next.
function Key([switch]$Public) { $wg = '"C:\Program Files\WireGuard\wg.exe"'; "$(cmd.exe /d /s /c "$wg genkey$(if ($Public) { " | $wg pubkey" })")".Trim() }
function Line($more = '') { Run 'net' "line gate=$gate $more" }
# ---- what is made, what has to be said, what must not be said ----
$calm = 'fine right now'
$all = [ordered]@{
    'fine'       = { Line }, 'fine right now', 'hosts|firewall'
    'pings-shut' = { }, 'fine right now', 'let measurements'                                  # as on many company and mobile networks
    'dns-dead'   = { Line; Run 'net' "drop dns:$server" }, 'looks up names.*does not answer', $calm
    'dns-slow'   = { Line 'dns=1500' }, 'looked up slowly', $calm
    'hosts'      = { Line; Add-Content $hosts "`r`n203.0.113.5 www.example.com"; ipconfig /flushdns | Out-Null }, 'www\.example\.com', ''
    'proxy'      = { Line; Set-ItemProperty $internet ProxyEnable 1; Set-ItemProperty $internet ProxyServer '127.0.0.1:7890' }, 'program that is not running', $calm
    'card-off'   = { Disable-NetAdapter -Name $card.Name -Confirm:$false; Start-Sleep 4 }, 'switched off', 'router'
    'no-address' = { Run 'net' 'drop dhcp'; ipconfig /release | Out-Null; $n = 0; while ($n++ -lt 20 -and -not (Get-NetIPAddress -InterfaceIndex $card.ifIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue | Where-Object IPAddress -like '169.254.*')) { Start-Sleep 3 } }, 'no address', 'not connected to a network'
    'gateway'    = { Set-NetIPInterface -InterfaceIndex $card.ifIndex -Dhcp Disabled; Remove-NetRoute -InterfaceIndex $card.ifIndex -DestinationPrefix 0.0.0.0/0 -Confirm:$false -ErrorAction SilentlyContinue; Get-NetIPAddress -InterfaceIndex $card.ifIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue | Remove-NetIPAddress -Confirm:$false -ErrorAction SilentlyContinue
                     New-NetIPAddress -InterfaceIndex $card.ifIndex -IPAddress $own.IPAddress -PrefixLength $own.PrefixLength -DefaultGateway (($own.IPAddress -replace '\d+$', '') + '251') | Out-Null; Start-Sleep 5 }, 'by hand', ''
    'router-off' = { Run 'net' 'drop all' }, 'router does not answer', 'by hand'
    'line-off'   = { Line 'loss=100'; Run 'net' 'drop all' }, 'no internet behind it', ''
    'ipv6'       = { Line; New-NetIPAddress -InterfaceIndex $card.ifIndex -IPAddress 2001:db8::10 -PrefixLength 64 -DefaultGateway 2001:db8::1 | Out-Null; Start-Sleep 4 }, 'IPv6', $calm
    'one-site'   = { Line; New-NetFirewallRule -DisplayName volt-trial -Direction Outbound -RemoteAddress 203.0.113.0/24 -Action Block | Out-Null }, 'only one site', ''
    'loss'       = { Line 'loss=10' }, 'behind your router', 'own traffic takes'
    'late'       = { Line 'outside=20,12' }, 'behind your router', 'own traffic takes'
    'home'       = { Line 'router=2,15 outside=22,15' }, 'begins at home', ''
    'dumb-router' = { Line 'outside=20,12 silent' }, 'delay', 'At home everything is steady'
    'satellite'  = { Line 'outside=620,0'; ping -n 8 -w 1000 1.1.1.1 | Select-String 'Reply|timed|Lost' | ForEach-Object { "   ping -w 1000: $_" | Out-Host } }, 'slow to answer', 'own traffic'
    'upload'     = { Line 'outside=20,40'; Run 'cloudsync' 'send 20' }, 'own traffic', ''
    'small-line' = { Line 'outside=20,40'; Run 'cloudsync' 'send 2.5' }, 'own traffic', 'At home everything is steady'      # ADSL: 3 Mbit/s are all there is
    'full-line'  = { Line 'outside=450,0'; Run 'cloudsync' 'send 20' }, 'own traffic', 'satellite'                           # late, but evenly late
    'home-upload' = { Line 'router=2,40 outside=22,40'; Run 'cloudsync' 'send 40' }, 'own traffic', ''                       # the Wi-Fi is full of it
    'firewall'   = { Line; New-NetFirewallRule -DisplayName volt-trial -Direction Outbound -Program "$env:windir\System32\curl.exe" -Action Block | Out-Null }, 'curl', ''
    'portal'     = { Line; Stop-Service W3SVC, WAS -Force -ErrorAction SilentlyContinue; Run 'net' 'portal'; Add-Content $hosts "`r`n127.0.0.2 www.msftconnecttest.com"; ipconfig /flushdns | Out-Null }, 'sign-in', $calm
    'vpn-dead'   = { Line; "[Interface]`nPrivateKey = $(Key)`nAddress = 10.77.0.2/32`n[Peer]`nPublicKey = $(Key -Public)`nAllowedIPs = 0.0.0.0/1, 128.0.0.0/1`nEndpoint = 192.0.2.7:51820" | Set-Content "$work\volttrial.conf" -Encoding ascii
                     & 'C:\Program Files\WireGuard\wireguard.exe' /installtunnelservice "$work\volttrial.conf"; Start-Sleep 8 }, 'VPN lets nothing through', $calm
    # With everything in one route WireGuard blocks whatever goes beside it, the router included.
    'vpn-blocks' = { Line; "[Interface]`nPrivateKey = $(Key)`nAddress = 10.77.0.2/32`n[Peer]`nPublicKey = $(Key -Public)`nAllowedIPs = 0.0.0.0/0`nEndpoint = 192.0.2.7:51820" | Set-Content "$work\volttrial.conf" -Encoding ascii
                     & 'C:\Program Files\WireGuard\wireguard.exe' /installtunnelservice "$work\volttrial.conf"; Start-Sleep 8 }, 'while the VPN is on', 'router does not answer|behind it'
    'clock'      = { Line; Stop-Service vmictimesync, w32time -Force -ErrorAction SilentlyContinue; $script:set = [Diagnostics.Stopwatch]::StartNew(); $script:right = [DateTime]::UtcNow; Set-Date (Get-Date).AddYears(1) | Out-Null }, 'clock|date', $calm
}
if (-not $Cases -or $Cases -match 'vpn') { Invoke-WebRequest 'https://download.wireguard.com/windows-client/wireguard-amd64-0.5.3.msi' -OutFile "$work\wg.msi" -TimeoutSec 120; Start-Process msiexec "/i $work\wg.msi /qn DO_NOT_LAUNCH=1" -Wait }
$wrong = @{}; $sum = @()
foreach ($case in $(if ($Cases) { $Cases.Split(',') } else { $all.Keys })) {
    $make, $expected, $never = $all[$case]
    if (-not $never) { $never = 'nothing of this kind' } # Windows PowerShell drops an empty argument
    "---- $case"; Guard
    try {
        & $make
        foreach ($a in $askers) { $o = & $a[1] $case $expected $never 2>&1 | ForEach-Object { "$_" }; $o | ForEach-Object { $_ -replace '^(RIGHT|WRONG|SILENT) ', "`$1 [$($a[0])] " }; $said = if ($o -match '^RIGHT') { 'right' } elseif ($o -match '^SILENT') { 'silent' } else { 'wrong' }; if ($said -ne 'right') { $wrong[$a[0]]++ }; $sum += "$case [$($a[0])] $said" }
    }
    catch { "   the trial itself failed: $($_.Exception.Message)" }
    finally {
        # The clock first, or the task that guards everything would run at once or never.
        if ($case -eq 'clock') { Set-Date ($script:right + $script:set.Elapsed).ToLocalTime() | Out-Null; Start-Service w32time, vmictimesync -ErrorAction SilentlyContinue }
        Set-ItemProperty $internet ProxyEnable 0; Remove-ItemProperty $internet ProxyServer -ErrorAction SilentlyContinue
        powershell -NoProfile -ExecutionPolicy Bypass -File "$work\back.ps1" 2>&1 | Out-Null; ipconfig /flushdns | Out-Null
        foreach ($i in 1..20) { if (Resolve-DnsName github.com -DnsOnly -QuickTimeout -ErrorAction SilentlyContinue) { break }; Start-Sleep 3 }; if ($i -eq 20) { '   the line did not come back' }
    }
}
schtasks /delete /f /tn volt-trial 2>&1 | Out-Null
"#### in short"; $sum; foreach ($a in $askers) { "$($a[0]): $([int]$wrong[$a[0]]) not right" }
