# A real Volt is killed in the middle of its background recording and started again. How many of the last seconds are left?
# The answer is measured against the clock, not against the recording itself.
param([Parameter(Mandatory)][string]$Volt, [Parameter(Mandatory)][string]$Python, [int]$Seconds = 95)
. "$PSScriptRoot\quiet.ps1"
$work = "$env:TEMP\volt-kill"; Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
Copy-Item $Volt $work -Recurse; Set-Content "$work\portable.txt" ''; New-Item -ItemType Directory "$work\data" -Force | Out-Null
[IO.File]::WriteAllText("$work\data\settings.json", '{"CheckUpdates":false,"AlwaysAdmin":false,"AutoRecordGames":false,"AutoRecordIntroduced":true,"WelcomeDismissed":true}')
$env:VOLT_NO_ELEVATE = '1'; $env:VOLT_START_MINIMIZED = '1'; $env:PYTHONIOENCODING = 'utf-8'
$p = Start-Process "$work\Volt.exe" -PassThru -WindowStyle Hidden; Start-Sleep $Seconds
Stop-Process -Id $p.Id -Force; $killed = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds(); Start-Sleep 2
$q = Start-Process "$work\Volt.exe" -ArgumentList '--lang=ru' -PassThru -WindowStyle Hidden; Start-Sleep 25; Stop-Process -Id $q.Id -Force; Start-Sleep 1
@'
import sqlite3, sys
d = sqlite3.connect(sys.argv[1]); killed = int(sys.argv[2])
rows = d.execute("select s.id, s.kind, s.name, count(*), min(f.utc_ms), max(f.utc_ms), max(f.seq) + 1 from sessions s join frames f on f.session_id = s.id where s.kind = 'manual' group by s.id").fetchall()
if not rows: print('NOTHING LEFT')
for r in rows: print(f"{r[2]}: {r[3]} frames of {r[6]}, {(r[5] - r[4]) / 1000:.0f} s long, lost before the end: {(killed - r[5]) / 1000:.1f} s")
'@ | Set-Content "$work\read.py" -Encoding utf8
& $Python "$work\read.py" "$work\data\volt.db" $killed
Get-Content "$work\data\volt.log" -Encoding UTF8 -ErrorAction SilentlyContinue
"logs left: $(@(Get-ChildItem "$work\data" -Filter 'recording-*.log').Count)"
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
