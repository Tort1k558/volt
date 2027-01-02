# Does Volt change Windows as it says, and does everything come back? Recycle Bin on two drives, page file, hibernation, Explorer, saving
# to a full drive, and two users with a Volt at the same moment (the second one in session 0, by a scheduled task).
# It CHANGES the PC it runs on, so it runs on the servers of GitHub only. About five minutes; with -Components half an hour more.
# RIGHT or WRONG. -Old: the code of an older version, which lacks some of the calls.
param([switch]$Components, [switch]$PageFile, [switch]$Old, [string]$Repo = (Resolve-Path "$PSScriptRoot\..\..").Path)
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This changes Windows and runs on the servers of GitHub only.' }
$work = 'C:\volt-changes'; New-Item -ItemType Directory "$work\p", "$work\f" -Force | Out-Null; icacls $work /grant '*S-1-1-0:(OI)(CI)F' | Out-Null
Copy-Item "$PSScriptRoot\changes\changes.cs.txt" "$work\p\Program.cs"
"<Project Sdk=`"Microsoft.NET.Sdk`"><PropertyGroup><OutputType>Exe</OutputType><AssemblyName>Volt.Tests</AssemblyName><TargetFramework>net10.0-windows</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable>$(if ($Old) { '<DefineConstants>OLD</DefineConstants>' })<RuntimeIdentifier>win-x64</RuntimeIdentifier><SelfContained>true</SelfContained></PropertyGroup><ItemGroup><ProjectReference Include=`"$Repo\src\Volt.Windows\Volt.Windows.csproj`"/><ProjectReference Include=`"$Repo\src\Volt.Storage\Volt.Storage.csproj`"/></ItemGroup></Project>" | Set-Content "$work\p\c.csproj" -Encoding utf8
$b = dotnet publish "$work\p\c.csproj" -c Release -o "$work\out" -v q --nologo 2>&1; if ($LASTEXITCODE) { $b | Select-String 'error' | Select-Object -Unique -First 10 | ForEach-Object Line; exit 1 }; $exe = "$work\out\Volt.Tests.exe"
function Judge($ok, $text) { "$(if ($ok) { 'RIGHT' } else { 'WRONG' }) $text" }
if ($Components) { '---- component cleanup'; & $exe components; exit 0 }
if ($PageFile) { & $exe page; exit 0 }

'---- Recycle Bin with real contents on two drives'
"create vdisk file=`"$work\d.vhdx`" maximum=3000 type=expandable", "select vdisk file=`"$work\d.vhdx`"", 'attach vdisk', 'create partition primary', 'format fs=ntfs quick label=bin', 'assign letter=V' | Set-Content "$work\dp.txt" -Encoding ascii; $null = diskpart /s "$work\dp.txt"
Add-Type -AssemblyName Microsoft.VisualBasic
foreach ($d in 'C:\volt-bin', 'V:\volt-bin') { New-Item -ItemType Directory $d, "$d\folder", "$d\stays" -Force | Out-Null; & $exe fill $d 3; & $exe fill "$d\folder" 4; & $exe fill "$d\stays" 1
    foreach ($f in 0..2) { [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteFile("$d\f$f.bin", 'OnlyErrorDialogs', 'SendToRecycleBin') }; [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteDirectory("$d\folder", 'OnlyErrorDialogs', 'SendToRecycleBin') }
& $exe bin 'V:\'
New-Item -ItemType Directory C:\volt-else\Temp -Force | Out-Null; & $exe fill C:\volt-else\Temp 2
$o = & $exe clean-other C:\volt-else\Temp; Judge ($o -match 'bin afterwards \(14680064, 8\)') "another category leaves the bin alone: $o"
$o = @(& $exe clean-bin); Judge ($o[0] -match 'promised 14680064 in 8, freed 14680064 in 8, skipped 0, left \(0, 0\)') $o[0]; $o[1]
Judge ((Test-Path C:\volt-bin\stays\f0.bin) -and (Test-Path V:\volt-bin\stays\f0.bin)) 'files beside them stay'

'---- saving over a file on a full drive'
& $exe fill V:\ 1; Set-Content V:\report.html 'the old one' -NoNewline
$fill = [int]((Get-PSDrive V).Free / 1MB) - 100; fsutil file createnew V:\big.bin ($fill * 1MB) | Out-Null
$o = & $exe save V:\report.html; Judge ((Get-Content V:\report.html -Raw -ErrorAction SilentlyContinue) -eq 'the old one') "the old file is still there: $o; files: $((Get-ChildItem V:\ -File).Name -join ', ')"
Remove-Item V:\big.bin

'---- page file'; & $exe page
'---- hibernation'; & $exe hibernation

'---- two users at once'
$pw = 'Vt!' + [Guid]::NewGuid().ToString('N').Substring(0, 9); net user volttwo $pw /add | Out-Null; net localgroup Administrators volttwo /add | Out-Null; net user voltthree $pw /add | Out-Null
# Runs as another user in session 0; the answer comes in a file.
function Other($user, $name, [string[]]$a) {
    $cmd = "$work\f\$name.cmd"; "@echo off`r`n`"$exe`" $($a -join ' ') > `"$work\f\$name.txt`" 2>&1`r`necho done > `"$work\f\$name.done`"" | Set-Content $cmd -Encoding ascii
    $s = New-ScheduledTaskAction -Execute cmd.exe -Argument "/c `"$cmd`""; Register-ScheduledTask "volt-$name" -Action $s -User $user -Password $pw -RunLevel $(if ($user -eq 'volttwo') { 'Highest' } else { 'Limited' }) -Force | Out-Null; Start-ScheduledTask "volt-$name" }
function Until($file) { foreach ($i in 1..300) { if (Test-Path $file) { return $true }; Start-Sleep -Milliseconds 200 }; "no $file"; return $false }
function Answer($name) { $null = Until "$work\f\$name.done"; (Get-Content "$work\f\$name.txt" -ErrorAction SilentlyContinue) -join ' | ' }
$batch = (New-Object Security.Principal.SecurityIdentifier('S-1-5-32-544')).Translate([Security.Principal.NTAccount]).Value
# The right to run as a task, for the user without administrator rights.
secedit /export /cfg "$work\s.inf" /areas USER_RIGHTS | Out-Null; $sid = (Get-LocalUser voltthree).SID.Value; (Get-Content "$work\s.inf") -replace '^(SeBatchLogonRight = .*)$', "`$1,*$sid" | Set-Content "$work\s2.inf" -Encoding unicode; secedit /configure /db "$work\s.sdb" /cfg "$work\s2.inf" /areas USER_RIGHTS | Out-Null

# a) One moves a folder, the other tidies up "unfinished" moves of the same folder.
$from = 'C:\volt-shared\models'; $to = 'V:\VoltMoved\models'; New-Item -ItemType Directory $from -Force | Out-Null; & $exe fill $from 20; $before = (Get-ChildItem $from | Get-FileHash).Hash -join ','
Other volttwo move @('hold-move', "$work\f\m", $from, $to); $null = Until "$work\f\m.ready"
$o = & $exe tidy x $from $to; Set-Content "$work\f\m.go" ''; $m = Answer move
$after = (Get-ChildItem $from -ErrorAction SilentlyContinue | Get-FileHash).Hash -join ','
Judge ($after -eq $before -and $m -match 'moved' -and $o -match 'elsewhere') "a move of another user: here '$o', there '$m', all files right $($after -eq $before)"

# b) Two black boxes.
Other volttwo box @('record', "$work\f\b"); $null = Until "$work\f\b.ready"
$p = Start-Process $exe -ArgumentList 'record', "$work\f\a" -PassThru -NoNewWindow -RedirectStandardOutput "$work\f\a.txt"; $null = Until "$work\f\a.ready"; Start-Sleep 4
Set-Content "$work\f\b.go" ''; $there = Answer box; Set-Content "$work\f\a.go" ''; $p.WaitForExit(60000) | Out-Null; $here = Get-Content "$work\f\a.txt"
Judge ($there -match 'saved' -and $here -match 'saved') "two black boxes: here '$here', there '$there'"
"traces left: $((logman query -ets | Select-String 'Volt\S*' | ForEach-Object { $_.Matches[0].Value }) -join ', ')"

# c) One folder for the data, the second user without administrator rights.
$data = "$work\data"; New-Item -ItemType Directory $data -Force | Out-Null
$p = Start-Process $exe -ArgumentList 'database', $data, "$work\f\d" -PassThru -NoNewWindow -RedirectStandardOutput "$work\f\d.txt"; $null = Until "$work\f\d.ready"
Set-Content "$work\f\e.go" ''; Other voltthree data @('database', $data, "$work\f\e"); $o = Answer data
Set-Content "$work\f\d.go" ''; $p.WaitForExit(60000) | Out-Null; Judge ($o -match 'open, set aside: nothing, in memory False') "the same data folder: here '$(Get-Content "$work\f\d.txt")', there '$o'; files: $((Get-ChildItem $data).Name -join ', ')"

if (-not $Old) { # d) The mark for the graphics card, held by a user without rights and by an administrator.
    foreach ($u in 'voltthree', 'volttwo') { Other $u "g$u" @('hold-once', "$work\f\g$u"); $null = Until "$work\f\g$u.ready"; Set-Content "$work\f\h$u.go" ''; $o = & $exe hold-once "$work\f\h$u"; Set-Content "$work\f\g$u.go" ''; $t = Answer "g$u"; $o2 = & $exe hold-once "$work\f\h$u"
        Judge ($o -eq 'refused' -and $t -eq 'mine' -and $o2 -eq 'mine') "one card, held by ${u}: there '$t', here '$o', afterwards '$o2'" } }

'---- Explorer'
# Another user's Explorer: the same file name in session 0.
Copy-Item "$env:WINDIR\System32\ping.exe" "$work\f\explorer.exe"; $mui = "$work\f\en-US"; New-Item -ItemType Directory $mui -Force | Out-Null; Copy-Item "$env:WINDIR\System32\en-US\ping.exe.mui" "$mui\explorer.exe.mui" -ErrorAction SilentlyContinue
$s = New-ScheduledTaskAction -Execute "$work\f\explorer.exe" -Argument '-n 200 127.0.0.1'; Register-ScheduledTask volt-explorer -Action $s -User volttwo -Password $pw -Force | Out-Null; Start-ScheduledTask volt-explorer; Start-Sleep 3
$me = (Get-Process -Id $PID).SessionId; $theirs = Get-Process explorer -ErrorAction SilentlyContinue | Where-Object SessionId -ne $me; $mine = Get-Process explorer -ErrorAction SilentlyContinue | Where-Object SessionId -eq $me
"own session $me with $(@($mine).Count) Explorer, other sessions with $(@($theirs).Count)"
& $exe explorer; Start-Sleep 5; $now = Get-Process explorer -ErrorAction SilentlyContinue
Judge (@($now | Where-Object SessionId -eq $me).Count -ge 1 -and -not @($now | Where-Object { $mine.Id -contains $_.Id }).Count) 'the own one was restarted'
Judge (@($theirs).Count -ge 1 -and @($now | Where-Object { $theirs.Id -contains $_.Id }).Count -eq @($theirs).Count) 'that of another user goes on'
Get-Process explorer -ErrorAction SilentlyContinue | Where-Object Path -like "$work*" | Stop-Process -Force
