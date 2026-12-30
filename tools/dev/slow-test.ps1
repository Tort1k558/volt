# Is the answer to "The PC is slow" right? Makes the PC slow in known ways and compares. Loads the PC heavily, so it runs on the
# servers of GitHub only.
param([Parameter(Mandatory)][string]$Library)
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This makes the PC slow on purpose and runs on the servers of GitHub only.' }
$work = 'C:\t\volt-slow'; New-Item -ItemType Directory $work -Force | Out-Null; $script:bad = 0
$packages = (Get-Content "$PSScriptRoot\..\..\Directory.Packages.props") -join "`n"
function Package($name) { $v = [regex]::Match($packages, "Include=`"$([regex]::Escape($name))`" Version=`"([^`"]+)`"").Groups[1].Value; "<PackageReference Include=`"$name`" Version=`"$v`"/>" }
"<Project Sdk=`"Microsoft.NET.Sdk`"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0-windows</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><AllowUnsafeBlocks>true</AllowUnsafeBlocks></PropertyGroup><ItemGroup><Reference Include=`"Volt.Windows`"><HintPath>$Library\Volt.Windows.dll</HintPath></Reference><Reference Include=`"Volt.Core`"><HintPath>$Library\Volt.Core.dll</HintPath></Reference>$(Package 'System.Management')$(Package 'System.Diagnostics.EventLog')$(Package 'Microsoft.Diagnostics.Tracing.TraceEvent')</ItemGroup></Project>" | Set-Content "$work\s.csproj" -Encoding utf8
Copy-Item "$PSScriptRoot\slow.cs.txt" "$work\Program.cs"
$b = dotnet build "$work\s.csproj" -c Release -v q --nologo 2>&1; if ($LASTEXITCODE) { $b | Select-String ' error ' | Select-Object -Unique -First 8 | ForEach-Object Line; exit 1 }
$bin = (Get-ChildItem "$work\bin" -Recurse -Filter s.exe | Select-Object -First 1).DirectoryName
# Every guilty program gets a name of its own, as in real life.
function Named($name) { Copy-Item "$bin\s.exe" "$bin\$name.exe" -Force; "$bin\$name.exe" }
function Look($title, $expected) {
    $o = & "$bin\s.exe" look 2>&1 | ForEach-Object { "$_" }; $answer = "$($o | Select-String '^ANSWER' | Select-Object -First 1)" -replace '^ANSWER ', ''
    if ($answer.Trim() -match "^($expected)$") { "ok    ${title}: $answer" } else { "WRONG ${title}: $answer, expected $expected"; $script:bad++ }
    $o | Select-Object -Skip 1
}
function End($name) { Get-Process $name -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 3 }
$cores = [Environment]::ProcessorCount; $all = [int]((Get-CimInstance Win32_ComputerSystem).TotalPhysicalMemory / 1MB)
"$cores processors, $all MB, $((Get-CimInstance Win32_OperatingSystem).Caption)"
Start-Sleep 20
Look 'nothing at all' 'fine'

$e = Named 'hog'; Start-Process $e -ArgumentList 'spin', $cores, 40 -WindowStyle Hidden; Start-Sleep 3; Look 'one program on all processors' 'cpu hog.exe'; End 'hog'
$e = Named 'single'; Start-Process $e -ArgumentList 'spin', 1, 40 -WindowStyle Hidden; Start-Sleep 3; Look 'one thread at full speed' 'thread single.exe'; End 'single'

# A browser: 60 processes of one name. Together they take about one processor, but none of them hangs.
$e = Named 'browser'; 1..60 | ForEach-Object { Start-Process $e -ArgumentList 'tabs', 40, 2, 90 -WindowStyle Hidden }; Start-Sleep 15
Look 'sixty tabs with a little work' 'fine'; End 'browser'

# Real programs of Windows at work. Before the memory runs out: afterwards all others fetch theirs back from the page file.
Set-MpPreference -DisableRealtimeMonitoring $false -ErrorAction SilentlyContinue; Set-MpPreference -ScanAvgCPULoadFactor 100 -ErrorAction SilentlyContinue
$job = Start-Job { foreach ($i in 1..5) { Start-MpScan -ScanType CustomScan -ScanPath 'C:\Program Files'; Start-MpScan -ScanType CustomScan -ScanPath C:\Windows } }; Start-Sleep 25
"   scan running: $((Get-Process MsMpEng -ErrorAction SilentlyContinue).Count), $($job.State)"; Look 'the antivirus scans' '(cpu|disk|thread) MsMpEng.exe'; Stop-Job $job; Remove-Job $job -Force; Start-Sleep 15
$p = Start-Process dism.exe -ArgumentList '/Online /Cleanup-Image /RestoreHealth' -PassThru -WindowStyle Hidden; Start-Sleep 25
"   repair running: $(-not $p.HasExited)"; # When it leaves the drive time enough for others, nothing holds the PC up, and that is the right answer too.
Look 'Windows works on its own parts' '(cpu|disk|thread) .*(TiWorker|Dism|DismHost|Registry).*|fine'; if (-not $p.HasExited) { $p.Kill() }; End 'TiWorker'

# Memory runs out. What a leak has taken and never touches again, Windows compresses or writes to the drive.
$e = Named 'leaky'; Start-Process $e -ArgumentList 'leak', 300, 60000, 150 -WindowStyle Hidden; Start-Sleep 60
"   by Windows itself: $((Get-Process | Sort-Object PrivateMemorySize64 -Descending | Select-Object -First 3 | ForEach-Object { "$($_.Name) $([int]($_.PrivateMemorySize64 / 1MB)) MB asked for, $([int]($_.WorkingSet64 / 1MB)) MB in memory" }) -join '; ')"
Look 'a leak fills the memory' 'memory leaky.exe'
$e = Named 'worker'; Start-Process $e -ArgumentList 'leak', 200, 3000, 60 -WindowStyle Hidden; Start-Sleep 25
Look 'a leak, and another program needs memory' 'memory leaky.exe'; End 'worker'; End 'leaky'

# The drive: a program that only reads.
$file = "$work\big.bin"; $f = [IO.File]::Create($file); $part = New-Object byte[] (4MB); (New-Object Random 1).NextBytes($part); 1..1000 | ForEach-Object { $f.Write($part, 0, $part.Length) }; $f.Close()
$e = Named 'reader'; Start-Process $e -ArgumentList 'read', $file, 40 -WindowStyle Hidden; Start-Sleep 4; Look 'a program reads all the time' 'disk reader.exe'; End 'reader'

# What is no program: a limit in the power plan, and a drive without room.
$plan = (powercfg.exe /getactivescheme) -replace '.*: ([0-9a-f-]{36}).*', '$1'
powercfg.exe /setacvalueindex $plan 54533251-82be-4824-96c1-47b60b740d00 bc5038f7-23e0-4960-96da-33abaf5935ec 50; powercfg.exe /setactive $plan
Look 'the power plan holds the processor' 'plan'
powercfg.exe /setacvalueindex $plan 54533251-82be-4824-96c1-47b60b740d00 bc5038f7-23e0-4960-96da-33abaf5935ec 100; powercfg.exe /setactive $plan
$room = (Get-PSDrive C).Free - 3GB; $f = [IO.File]::Create("$work\full.bin"); $f.SetLength($room); $f.Close(); "   free: $([int]((Get-PSDrive C).Free / 1MB)) MB"
Look 'the system drive is almost full' 'full'; Remove-Item "$work\full.bin"
Look 'nothing any more' 'fine'
"$script:bad wrong"
