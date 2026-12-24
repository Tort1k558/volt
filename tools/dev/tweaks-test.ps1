# Every setting of "Windows settings" for real: applied, undone, and Windows compared with what it was, by its own tools and not
# by the code of Volt. CHANGES WINDOWS, so it refuses to run anywhere but on the disposable servers of GitHub.
param([Parameter(Mandatory)][string]$Library)
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This changes Windows and runs on the servers of GitHub only.' }
$ErrorActionPreference = 'Continue'
$management = (Select-String "$PSScriptRoot\..\..\Directory.Packages.props" -Pattern 'Include="System\.Management" Version="([^"]+)"').Matches[0].Groups[1].Value
$work = "$env:TEMP\volt-tweaks"; New-Item -ItemType Directory $work -Force | Out-Null
"<Project Sdk=`"Microsoft.NET.Sdk`"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0-windows</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup><ItemGroup><Reference Include=`"Volt.Windows`"><HintPath>$Library\Volt.Windows.dll</HintPath></Reference><Reference Include=`"Volt.Core`"><HintPath>$Library\Volt.Core.dll</HintPath></Reference><PackageReference Include=`"System.Management`" Version=`"$management`"/></ItemGroup></Project>" | Set-Content "$work\t.csproj" -Encoding utf8
Copy-Item "$PSScriptRoot\tweaks.cs.txt" "$work\Program.cs"
$b = dotnet build "$work\t.csproj" -c Release -v q --nologo 2>&1; if ($LASTEXITCODE) { $b | Select-String ' error ' | Select-Object -Unique -First 6 | ForEach-Object Line; exit 1 }
$exe = (Get-ChildItem "$work\bin" -Recurse -Filter t.exe | Select-Object -First 1).FullName
$keys = 'HKCU\System\GameConfigStore', 'HKCU\Software\Microsoft', 'HKCU\Software\Policies', 'HKCU\Control Panel', 'HKLM\SOFTWARE\Policies', 'HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies',
    'HKLM\SOFTWARE\Microsoft\WindowsUpdate\UX', 'HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers', 'HKLM\SYSTEM\CurrentControlSet\Control\Power', 'HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Power', 'HKLM\SYSTEM\CurrentControlSet\Control\DeviceGuard'
function Look {
    $all = @{}
    foreach ($k in $keys) {
        reg.exe export $k "$work\k.reg" /y 2>&1 | Out-Null; $path = ''
        if (Test-Path "$work\k.reg") { foreach ($l in [IO.File]::ReadAllLines("$work\k.reg")) { if ($l.StartsWith('[')) { $path = $l; $all[$path] = '' } elseif ($l -match '^("(?:[^"\\]|\\.)*"|@)=(.*)$') { $all["$path $($Matches[1])"] = $Matches[2] } }; Remove-Item "$work\k.reg" }
    }
    foreach ($s in 'DiagTrack', 'dmwappushservice', 'MapsBroker', 'TrkWks', 'RemoteRegistry', 'RetailDemo', 'WMPNetworkSvc', 'Fax', 'Spooler', 'WSearch', 'XblGameSave') {
        $c = Get-CimInstance Win32_Service -Filter "Name='$s'"; $all["service $s"] = "$($c.StartMode) delayed=$($c.DelayedAutoStart) $($c.State)"
    }
    $all['power plan'] = "$(powercfg.exe /getactivescheme)"; $all['power plans'] = (powercfg.exe /list | Sort-Object) -join '|'; $all['hibernation'] = "$(Test-Path C:\hiberfil.sys)"
    $all
}
# What Windows itself changes all the time is found by looking twice while nothing is done.
$first = Look; Start-Sleep 45; $second = Look
$noise = @{}; foreach ($k in @($first.Keys) + @($second.Keys)) { if ("$($first[$k])" -ne "$($second[$k])" -or $first.ContainsKey($k) -ne $second.ContainsKey($k)) { $noise[$k] = 1 } }; "changes by itself: $($noise.Count)"
function Compare-With($before, $title) {
    $now = Look; $n = 0
    foreach ($k in (@($before.Keys) + @($now.Keys) | Sort-Object -Unique)) {
        if ($noise.ContainsKey($k)) { continue }
        if ($before.ContainsKey($k) -ne $now.ContainsKey($k) -or "$($before[$k])" -ne "$($now[$k])") { $n++; if ($n -le 25) { "DIFFERENT after $title`: $k WAS $(if ($before.ContainsKey($k)) { $before[$k] } else { '(missing)' }) IS $(if ($now.ContainsKey($k)) { $now[$k] } else { '(missing)' })" } }
    }
    "${title}: $n differences in $($now.Count) values"
}
& $exe one "$work\j1.json" 2>&1 | ForEach-Object { "$_" }; Start-Sleep 5; Compare-With $second 'each one undone'
& $exe all "$work\j2.json" 2>&1 | ForEach-Object { "$_" }; Start-Sleep 5; Compare-With $second 'all applied (differences expected)' | Select-Object -Last 1
& $exe undo "$work\j2.json" 2>&1 | ForEach-Object { "$_" }; Start-Sleep 5; Compare-With $second 'all undone'