# Does Volt name the right suspect after a crash? Programs crash in known ways, Windows writes down what it always writes down, and the
# words of Volt are compared with the truth. Blue screens are made up from the codes and parameters Microsoft documents and are marked so:
# none of them is real.
# Makes programs crash and uses up the memory of the PC for a minute, so it runs on the servers of GitHub only. About five minutes.
# RIGHT, WRONG, or SILENT: Volt says nothing although something has happened.
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This makes programs crash on purpose and runs on the servers of GitHub only.' }
$repo = (Resolve-Path "$PSScriptRoot\..\..").Path; $work = 'C:\t\volt-crash'; New-Item -ItemType Directory "$work\report", "$work\net", "$work\bin" -Force | Out-Null
Copy-Item "$PSScriptRoot\crash\report.cs.txt" "$work\report\Program.cs"; Copy-Item "$PSScriptRoot\crash\net.cs.txt" "$work\net\Program.cs"; Copy-Item "$PSScriptRoot\crash\crash.cpp.txt" "$work\bin\crash.cpp"
"<Project Sdk=`"Microsoft.NET.Sdk`"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0-windows</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><UseWPF>true</UseWPF><RuntimeIdentifier>win-x64</RuntimeIdentifier><SelfContained>true</SelfContained><ValidateExecutableReferencesMatchSelfContained>false</ValidateExecutableReferencesMatchSelfContained></PropertyGroup><ItemGroup><ProjectReference Include=`"$repo\src\Volt.Desktop\Volt.Desktop.csproj`"/></ItemGroup></Project>" | Set-Content "$work\report\report.csproj" -Encoding utf8
function Check($out) { if ($LASTEXITCODE) { $out | Select-String ' error ' | Select-Object -Unique -First 10 | ForEach-Object Line; exit 1 } }
$say = "$work\say"
Check (dotnet publish "$work\report\report.csproj" -c Release -o $say -v q --nologo 2>&1)

'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings></PropertyGroup></Project>' | Set-Content "$work\net\net.csproj" -Encoding utf8
Check (dotnet build "$work\net\net.csproj" -c Release -o "$work\netout" -v q --nologo 2>&1)
$vs = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -property installationPath
Push-Location "$work\bin"
@"
@echo off
call "$vs\VC\Auxiliary\Build\vcvarsall.bat" x64 >nul
cl /nologo /EHsc /Od /MD /DPHYSICS /LD /Tp crash.cpp /Fe:physics.dll || exit 1
cl /nologo /EHsc /Od /MD /Tp crash.cpp physics.lib /Fe:needs.exe || exit 1
cl /nologo /EHsc /Od /MD /Tp crash.cpp physics.lib /Fe:crash.exe /link /DELAYLOAD:physics.dll || exit 1
mkdir refuses & cl /nologo /EHsc /Od /MD /DPHYSICS /DREFUSES /LD /Tp crash.cpp /Fe:refuses\physics.dll || exit 1
mkdir old & cl /nologo /EHsc /Od /MD /DPHYSICS /DOLD /LD /Tp crash.cpp /Fe:old\physics.dll || exit 1
mkdir broken & echo This is no library. > broken\physics.dll
call "$vs\VC\Auxiliary\Build\vcvarsall.bat" x86 >nul
mkdir x86 & cl /nologo /EHsc /Od /MD /DPHYSICS /LD /Tp crash.cpp /Fe:x86\physics.dll || exit 1
"@ | Set-Content build.cmd -Encoding ascii
$made = cmd /c build.cmd 2>&1; if ($LASTEXITCODE) { $made | Select-Object -Last 15 | ForEach-Object { "$_" }; 'the programs could not be built'; exit 1 }; Pop-Location

# Each in a folder of its own and under a name of its own, as Windows keeps them apart.
$cases = New-Object Collections.Generic.List[string]
function Program($name, $from, $library) {
    $d = "C:\Program Files\Trial $name"; New-Item -ItemType Directory $d -Force | Out-Null
    if ($from -eq 'net') { Copy-Item "$work\netout\*" $d -Recurse -Force; Rename-Item "$d\net.exe" "$name.exe" } else { Copy-Item "$work\bin\$from" "$d\$name.exe"; if ($library) { Copy-Item "$work\bin\$library" "$d\physics.dll" } }
    "$d\$name.exe"
}
function Crash($name, $from, $how, $library, $expected, $never = '') {
    $exe = Program $name $from $library; $script:cases.Add("$name;$expected;$never")
    if ($name -eq 'NoRuntime') { $f = "$(Split-Path $exe)\net.runtimeconfig.json"; (Get-Content $f -Raw) -replace '"version": "[\d.]+"', '"version": "99.0.0"' | Set-Content $f }
    $p = Start-Process $exe -ArgumentList "$how " -PassThru -WindowStyle Hidden; $null = $p.Handle
    if ($p.WaitForExit(60000)) { "   $name ended with $('{0:X8}' -f $p.ExitCode)" } else { "   $name did not end"; $p.Kill() }
}
# Nobody is there to answer a question of Windows.
Set-ItemProperty 'HKCU:\Software\Microsoft\Windows\Windows Error Reporting' DontShowUI 1 -ErrorAction SilentlyContinue
Crash 'OwnFault' 'crash.exe' 'own' 'physics.dll' "own module|own code" 'graphics|Windows module'
Crash 'LibraryFault' 'needs.exe' 'library' 'physics.dll' 'physics.dll.*(own module|own code|part of the program)' 'graphics|belongs to'
# Now and then nothing is left of the stack to handle the error, and Windows writes down an access violation in ntdll instead.
Crash 'DeepFault' 'crash.exe' 'stack' 'physics.dll' 'round in circles|program itself is at fault'
Crash 'IllegalFault' 'crash.exe' 'illegal' 'physics.dll' 'command it does not know'
Crash 'AbortFault' 'crash.exe' 'abort' 'physics.dll' 'stopped itself' 'Windows module'
Crash 'HeapFault' 'crash.exe' 'heap' 'physics.dll' 'damaged its own data' 'Windows module'
Crash 'DelayedGone' 'crash.exe' 'delayed' '' 'not found'
Crash 'LibraryGone' 'needs.exe' '' '' '(library|DLL).*(not found|missing)|(not found|missing).*(library|DLL)'
Crash 'LibraryRefuses' 'needs.exe' '' 'refuses\physics.dll' 'librar|DLL'
Crash 'LibraryWrongBits' 'needs.exe' '' 'x86\physics.dll' 'librar|DLL|32'
Crash 'LibraryOld' 'needs.exe' '' 'old\physics.dll' 'another version'
Crash 'LibraryBroken' 'needs.exe' '' 'broken\physics.dll' 'damaged' 'another version'
Crash 'NetError' 'net' 'error' '' 'InvalidOperationException'
Crash 'NetFile' 'net' 'file' '' 'missing or damaged'
Crash 'NetDeep' 'net' 'stack' '' 'round in circles'
Crash 'NetFast' 'net' 'failfast' '' 'stopped itself|did not handle'
Crash 'NoRuntime' 'net' '' '' '\.NET'
# Ended by somebody else: nothing is wrong with it.
$e = Program 'KilledOne' 'crash.exe' 'physics.dll'; $cases.Add('KilledOne;-'); $p = Start-Process $e -ArgumentList 'wait' -PassThru -WindowStyle Hidden; Start-Sleep 2; Stop-Process -Id $p.Id -Force
# A window that no longer answers, closed by the user.
$e = Program 'HangingOne' 'crash.exe' 'physics.dll'; $cases.Add('HangingOne;did not respond'); $p = Start-Process $e -ArgumentList 'hang' -PassThru; Start-Sleep 12; & "$work\bin\crash.exe" end; Start-Sleep 20; if (-not $p.HasExited) { '   the window is still there'; $p.Kill() }
# The PC has no memory left to promise, and two programs fail because of that.
$hog = Start-Process "$work\bin\crash.exe" -ArgumentList 'hog' -PassThru -WindowStyle Hidden; Start-Sleep 75
Crash 'NoMemory' 'crash.exe' 'memory' 'physics.dll' 'memory.*(close|page file)|no more memory|no memory left' 'own module'
Crash 'NetNoMemory' 'net' 'memory' '' 'no more memory|no memory left'
Stop-Process -Id $hog.Id -Force; Start-Sleep 20
$cases | Set-Content "$work\cases.txt" -Encoding utf8
'---- programs (real crashes)'; & "$say\report.exe" programs "$work\cases.txt" 2>&1 | ForEach-Object { "$_" }
'---- blue screens and sudden ends (documented, not real)'; & "$say\report.exe" screens 2>&1 | ForEach-Object { "$_" }
exit 0
