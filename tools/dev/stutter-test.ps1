# Does Volt name the right cause of a stutter? A game stutters in known ways, a real Volt records it, and its words are compared with
# the truth. Twice: with the examination of each stutter (administrator rights) and from the averages alone.
# Loads the PC, fills its memory and its drive, so it runs on the servers of GitHub only. About 4 minutes for each case.
# A graphics card is not there: what Volt says about one is checked with recorded data in StutterAnalysisTests.
# RIGHT, WRONG, or SILENT: it says that the game waited and that it cannot tell for what.
# -Plain: Volt does not examine single stutters, to see what that costs the game.
# -Volt: folder with a published Volt and PresentMon. -Cases: names separated by commas, empty = all.
param([Parameter(Mandatory)][string]$Volt, [string]$Cases = '', [switch]$Plain)
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This loads the PC on purpose and runs on the servers of GitHub only.' }
$blame = 'another program|got in the way|close this program|close it before|behind \d'
# name = program that is guilty, its kind, what has to be in the answer, what must not be in it
$all = [ordered]@{
    'none'      = '', '', 'no stutters|too few', '-'
    'limit30'   = '', '', 'no stutters|too few', '-'
    'self'      = '', '', 'inside the game', $blame
    'worker'    = '', '', 'inside the game', $blame
    'burst'     = '', '', 'inside the game', $blame
    'record'    = 'screenrec', 'record', 'inside the game', $blame
    'lock'      = 'scanner', 'lock', 'scanner', '-'
    'hog'       = 'encoder', 'hog', 'encoder', '-'
    'disk'      = '', '', 'loading data', $blame
    'files'     = '', '', 'loading data', $blame
    'reader'    = 'cloudsync', 'reader', 'cloudsync', 'Move the game to an SSD'
    'writer'    = 'download', 'writer', 'download', 'Move the game to an SSD'
    'memory'    = 'browser', 'memory', 'RAM|memory', 'Move the game to an SSD'
    'antivirus' = '', '', 'Defender|antivirus|Virus', '-'
    'limit'     = '', '', 'was waiting', $blame
    'driver'    = '', '', 'volttruth|driver held', 'inside the game|close this program|close it before'
}
$work = 'C:\t\volt-stutter'; New-Item -ItemType Directory "$work\game", "$work\report", "$work\files" -Force | Out-Null; $wrong = 0
$packages = (Get-Content "$PSScriptRoot\..\..\Directory.Packages.props") -join "`n"
function Package($name) { $v = [regex]::Match($packages, "Include=`"$([regex]::Escape($name))`" Version=`"([^`"]+)`"").Groups[1].Value; "<PackageReference Include=`"$name`" Version=`"$v`"/>" }
function Build($name, $more) {
    Copy-Item "$PSScriptRoot\stutter\$name.cs.txt" "$work\$name\Program.cs"
    "<Project Sdk=`"Microsoft.NET.Sdk`"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0-windows</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><AllowUnsafeBlocks>true</AllowUnsafeBlocks>$more</Project>" | Set-Content "$work\$name\$name.csproj" -Encoding utf8
    $b = dotnet build "$work\$name\$name.csproj" -c Release -v q --nologo 2>&1; if ($LASTEXITCODE) { $b | Select-String ' error ' | Select-Object -Unique -First 8 | ForEach-Object Line; exit 1 }
    (Get-ChildItem "$work\$name\bin" -Recurse -Filter "$name.exe" | Select-Object -First 1).DirectoryName
}
$bin = Build 'game' '</PropertyGroup><ItemGroup><PackageReference Include="Vortice.Direct3D11" Version="3.9.0"/></ItemGroup>'
if ($bin -is [array] -or -not (Test-Path "$bin\game.exe")) { $bin; exit 1 }
$refs = ('Volt', 'Volt.Core', 'Volt.Storage', 'Volt.Windows' | ForEach-Object { "<Reference Include=`"$_`"><HintPath>$Volt\$_.dll</HintPath></Reference>" }) -join ''
$say = Build 'report' "<UseWPF>true</UseWPF><RuntimeIdentifier>win-x64</RuntimeIdentifier><SelfContained>false</SelfContained></PropertyGroup><ItemGroup>$refs$(Package 'Microsoft.Data.Sqlite')</ItemGroup>"
if ($say -is [array] -or -not (Test-Path "$say\report.exe")) { $say; exit 1 }
# A driver that holds the processor on purpose. The headers come from the driver kit of Microsoft on NuGet; these servers run with test signing.
function Add-TruthDriver {
    $d = "$work\driver"; New-Item -ItemType Directory $d -Force | Out-Null; $v = '10.0.26100.6584'; $ProgressPreference = 'SilentlyContinue'
    Invoke-WebRequest "https://api.nuget.org/v3-flatcontainer/microsoft.windows.wdk.x64/$v/microsoft.windows.wdk.x64.$v.nupkg" -OutFile "$d\wdk.zip" -UseBasicParsing -TimeoutSec 300
    Expand-Archive "$d\wdk.zip" "$d\wdk" -Force; Copy-Item "$PSScriptRoot\stutter\driver.c.txt" "$d\volttruth.c"
    $km = (Get-ChildItem "$d\wdk" -Recurse -Filter ntddk.h | Select-Object -First 1).DirectoryName; $kit = 'C:\Program Files (x86)\Windows Kits\10'
    $cl = & 'C:\Program Files (x86)\Microsoft Visual Studio\Installer\vswhere.exe' -latest -find 'VC\Tools\MSVC\**\Hostx64\x64\cl.exe' | Select-Object -Last 1; $vc = (Split-Path $cl) -replace '\\bin\\.*', ''
    $include = @($km, "$km\crt", "$(Split-Path $km)\shared", "$vc\include") + @(Get-ChildItem "$kit\Include" -Directory | ForEach-Object { "$($_.FullName)\shared"; "$($_.FullName)\um" }) | Where-Object { Test-Path $_ } | ForEach-Object { '/I'; $_ }
    $lib = (Get-ChildItem "$d\wdk" -Recurse -Filter ntoskrnl.lib | Where-Object FullName -match '\\x64\\' | Select-Object -First 1).FullName
    $o = & $cl /nologo /kernel /c /W3 /GS- /O2 /D_AMD64_ /DAMD64 /D_WIN64 @include "/Fo$d\volttruth.obj" "$d\volttruth.c" 2>&1; if ($LASTEXITCODE) { $o | Select-Object -Last 8; return }
    $o = & "$(Split-Path $cl)\link.exe" /nologo /driver /subsystem:native /machine:x64 /nodefaultlib /entry:DriverEntry "/out:$d\volttruth.sys" "$d\volttruth.obj" $lib (Join-Path (Split-Path $lib) 'hal.lib') 2>&1; if ($LASTEXITCODE) { $o | Select-Object -Last 8; return }
    $c = New-SelfSignedCertificate -Type CodeSigningCert -Subject 'CN=Volt trial' -CertStoreLocation Cert:\CurrentUser\My
    $sign = (Get-ChildItem "$kit\bin" -Recurse -Filter signtool.exe | Where-Object FullName -match '\\x64\\' | Select-Object -Last 1).FullName
    & $sign sign /q /fd sha256 /sha1 $c.Thumbprint "$d\volttruth.sys" 2>&1 | Out-Null
    sc.exe create VoltTruth type= kernel start= demand binPath= "$d\volttruth.sys" | Out-Null; $o = sc.exe start VoltTruth; if ($LASTEXITCODE) { $o } else { 'loaded' }
}
# The files of the game and of others on the same drive.
$part = New-Object byte[] (4MB); (New-Object Random 1).NextBytes($part)
foreach ($n in 'game.bin', 'other.bin') { $f = [IO.File]::Create("$work\files\$n"); 1..300 | ForEach-Object { $f.Write($part, 0, $part.Length) }; $f.Close() }
New-Item -ItemType Directory "$work\files\parts" -Force | Out-Null; foreach ($i in 1..360) { [IO.File]::WriteAllBytes("$work\files\parts\$('{0:000}' -f $i).pak", $part) }
$env:VOLT_NO_ELEVATE = '1'; $env:VOLT_START_MINIMIZED = '1'
"$([Environment]::ProcessorCount) processors, $([int]((Get-CimInstance Win32_ComputerSystem).TotalPhysicalMemory / 1MB)) MB, page file $((Get-CimInstance Win32_PageFileUsage | ForEach-Object { "$($_.Name) $($_.AllocatedBaseSize) MB" }) -join ', ')"
foreach ($case in $(if ($Cases) { $Cases.Split(',') } else { $all.Keys })) {
    $program, $kind, $expected, $never = $all[$case]
    if ($case -eq 'driver') { $state = @(Add-TruthDriver); "   trial driver: $($state -join ' ')"; if ($state[-1] -ne 'loaded') { "WRONG ${case}: no driver, so no trial"; $wrong++; continue } }
    # Defender looks at everything the trial writes; it belongs into one case only.
    Set-MpPreference -DisableRealtimeMonitoring ($case -ne 'antivirus') -ErrorAction SilentlyContinue
    # The servers of GitHub leave out whole drives.
    if ($case -eq 'antivirus') { (Get-MpPreference).ExclusionPath | ForEach-Object { if ($_) { Remove-MpPreference -ExclusionPath $_ -ErrorAction SilentlyContinue } }; Start-Sleep 5; "   Defender watches: $((Get-MpComputerStatus -ErrorAction SilentlyContinue).RealTimeProtectionEnabled)" }
    Remove-Item "$work\volt" -Recurse -Force -ErrorAction SilentlyContinue; Copy-Item $Volt "$work\volt" -Recurse; Set-Content "$work\volt\portable.txt" ''; New-Item -ItemType Directory "$work\volt\data" -Force | Out-Null
    [IO.File]::WriteAllText("$work\volt\data\settings.json", '{"CheckUpdates":false,"AlwaysAdmin":false,"AutoRecordGames":true,"AutoRecordIntroduced":true,"WelcomeDismissed":true,"ExtraGames":["game"]' + $(if ($Plain) { ',"BlackBoxInGames":false' }) + '}'); Remove-Item "$work\made.csv" -ErrorAction SilentlyContinue
    $v = Start-Process "$work\volt\Volt.exe" -PassThru -WindowStyle Hidden; Start-Sleep 15
    $c = $null; if ($program) { Copy-Item "$bin\game.exe" "$bin\$program.exe" -Force; $c = Start-Process "$bin\$program.exe" -ArgumentList $kind, "$work\files" -PassThru -WindowStyle Hidden; if ($kind -eq 'memory') { Start-Sleep 30 } }
    $g = Start-Process "$bin\game.exe" -ArgumentList 'game', 205, "$work\made.csv", $case, "$work\files" -PassThru -WindowStyle Hidden
    if (-not $g.WaitForExit(330000)) { "   the game did not end"; $g.Kill() }
    if ($c) { Stop-Process -Id $c.Id -Force -ErrorAction SilentlyContinue }
    # The traces are read after the game.
    Start-Sleep 15; for ($i = 0; $i -lt 40 -and (Get-ChildItem "$work\volt\data\blackbox" -Filter *.etl -ErrorAction SilentlyContinue); $i++) { Start-Sleep 3 }; Start-Sleep 5
    Stop-Process -Id $v.Id -Force; Get-Process PresentMon -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 2
    if (-not (Test-Path "$work\made.csv")) { "WRONG ${case}: the game has not ended by itself"; $wrong++; continue }
    $o = & "$say\report.exe" "$work\volt\data" "$work\made.csv" $case $expected $never 2>&1 | ForEach-Object { "$_" }; $o
    $wrong += @($o | Where-Object { $_ -match '^(WRONG|NO RECORDING)' }).Count + $(if ($o -match '^(RIGHT|WRONG|NO REC)') { 0 } else { 1 })
    Remove-Item "$work\files\new-*", "$work\files\download.bin", "$work\files\video.bin" -Force -ErrorAction SilentlyContinue
}
"$wrong wrong"
