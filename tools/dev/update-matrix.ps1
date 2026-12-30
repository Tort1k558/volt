# Updates real old releases to the newest one, the way the button does it, and looks whether the recordings and settings are
# still there. Downloads from GitHub into %TEMP%; every copy has its own data and starts without a window or tray icon.
# -Package: a ZIP built from this code that is to play the old version named by -From, to test what is not released yet.
# Usage: update-matrix.ps1 -From 0.70.0,0.92.0 -To 0.127.0 -Python <python.exe>
param([Parameter(Mandatory)][string]$From, [Parameter(Mandatory)][string]$To, [Parameter(Mandatory)][string]$Python, [string]$Package)
. "$PSScriptRoot\quiet.ps1"
$env:VOLT_NO_ELEVATE = '1'; $env:VOLT_START_MINIMIZED = '1'; $env:PYTHONIOENCODING = 'utf-8'
$count = @'
import glob, sqlite3, sys
d = sys.argv[1]; f = glob.glob(d + '/volt.db')
if not f: print('no database'); sys.exit()
c = sqlite3.connect(f'file:{f[0]}?mode=ro', uri=True); q = lambda s: c.execute(s).fetchone()[0]
names = sorted(r[0] for r in c.execute("select name from sqlite_master where type='table' and name not like 'sqlite_%'"))
print(' '.join(f'{n}={q(f"select count(*) from [{n}]")}' for n in names if q(f'select count(*) from [{n}]')), '| form', q('pragma user_version'), '| check', q('pragma integrity_check'))
'@
function Get-Rows($folder) { $script:count | & $Python - $folder }
# $app comes from the found file and is the long form of the path. %TEMP% may be a short one (RUNNER~1), which no process shows.
function Stop-Copies($app) {
    $mine = { Get-Process Volt -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$app\*" } }
    & $mine | Stop-Process -Force; Start-Sleep 3
    if (& $mine) { '  LEFT RUNNING: a copy could not be stopped, what follows proves nothing' }
}
foreach ($v in $From.Split(',')) {
    $w = "$env:TEMP\volt-upd-$v"; Remove-Item $w -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory $w | Out-Null
    "=== $v"
    $full = if ($v -match '-') { $v } else { "$v-alpha.1" } # up to 0.201 all of them were called so
    if ($Package) { Copy-Item $Package "$w\old.zip" } else {
    try { Invoke-WebRequest "https://github.com/Tort1k558/volt/releases/download/v$full/Volt-$full-win-x64.zip" -OutFile "$w\old.zip" -UseBasicParsing } catch { "  no download: $($_.Exception.Message)"; continue } }
    Expand-Archive "$w\old.zip" "$w\x"; $exe = (Get-ChildItem "$w\x" -Recurse -Filter Volt.exe | Select-Object -First 1).FullName; $app = Split-Path $exe
    Set-Content "$app\portable.txt" ''; New-Item -ItemType Directory "$app\data" -Force | Out-Null
    [IO.File]::WriteAllText("$app\data\settings.json", '{"PeriodMs":2000,"CheckUpdates":false,"AlwaysAdmin":false,"AutoRecordGames":false,"AutoRecordIntroduced":true,"WelcomeDismissed":true,"Favorites":["cpu/load/total"]}')
    $p = Start-Process $exe -ArgumentList "--snapshot=$w\s1", '--snapshot-pages=settings', '--snapshot-wait=500', '--demo', '--lang=en' -PassThru -WindowStyle Hidden
    if (-not $p.WaitForExit(90000)) { Stop-Process -Id $p.Id -Force; '  the old version did not end' }
    $before = Get-Rows "$app\data"; "  before: $before"
    $p = Start-Process $exe -ArgumentList "--snapshot=$w\s2", '--snapshot-pages=overview', '--snapshot-wait=500', '--snapshot-update', '--lang=en' -PassThru -WindowStyle Hidden
    if (-not $p.WaitForExit(300000)) { Stop-Process -Id $p.Id -Force; '  the update did not end' }
    foreach ($f in 'error.txt', 'update.txt') { if (Test-Path "$w\s2\$f") { "  ${f}: $((Get-Content "$w\s2\$f" -TotalCount 2) -join ' ')" } }
    $new = $null
    for ($i = 0; $i -lt 60 -and -not $new; $i++) { Start-Sleep 1; $new = Get-Process Volt -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe -and (Get-Item $_.Path).VersionInfo.ProductVersion -like "$To*" } }
    if ($new) { Start-Sleep 12; $new.Refresh(); "  runs as $((Get-Item $exe).VersionInfo.ProductVersion): $(-not $new.HasExited), window shown: $($new.MainWindowHandle -ne 0), private $([int]($new.PrivateMemorySize64 / 1MB)) MB" } else { "  NOT UPDATED, file is $((Get-Item $exe).VersionInfo.ProductVersion)" }
    Stop-Copies $app
    $after = Get-Rows "$app\data"; "  after:  $after"
    $s = Get-Content "$app\data\settings.json" -Raw | ConvertFrom-Json; "  settings kept: $($s.PeriodMs -eq 2000 -and @($s.Favorites) -contains 'cpu/load/total' -and $s.AutoRecordGames -eq $false); can go back to: $((Get-Item -Force "$app\.volt-update\old\Volt.exe" -ErrorAction SilentlyContinue).VersionInfo.ProductVersion), state $((Get-Content "$app\.volt-update\state.txt" -TotalCount 1 -ErrorAction SilentlyContinue))"
    # And back again, the way the button "return to the previous version" does it.
    $began = Get-Date
    $p = Start-Process $exe -ArgumentList "--snapshot=$w\s3", '--snapshot-pages=overview', '--snapshot-wait=500', '--snapshot-revert', '--lang=en' -PassThru -WindowStyle Hidden
    if (-not $p.WaitForExit(120000)) { Stop-Process -Id $p.Id -Force; '  going back did not end' }
    if (Test-Path "$w\s3\error.txt") { "  error.txt: $((Get-Content "$w\s3\error.txt" -TotalCount 2) -join ' ')" }
    $old = $null
    for ($i = 0; $i -lt 60 -and -not $old; $i++) { Start-Sleep 1; $old = Get-Process Volt -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe -and $_.Id -ne $p.Id -and $_.StartTime -gt $began -and (Get-Item $_.Path).VersionInfo.ProductVersion -like "$v*" } }
    if ($old) {
        # Asked by path and not through the first process found: there may be two of them, and a list is never "not".
        $seen = Get-Date; $first = @($old | ForEach-Object { "$($_.Id) $((Get-CimInstance Win32_Process -Filter "ProcessId=$($_.Id)").CommandLine)" }); Start-Sleep 15
        $now = @(Get-CimInstance Win32_Process -Filter "Name='Volt.exe'" | Where-Object { $_.ExecutablePath -eq $exe -and $_.CreationDate -gt $began })
        "  went back to $((Get-Item $exe).VersionInfo.ProductVersion), runs: $($now.Count -gt 0)"
        "    first seen: $($first -join ' ; ') | after 15 s: $(($now | ForEach-Object { "$($_.ProcessId) $($_.CommandLine)" }) -join ' ; ')"
        Get-WinEvent -FilterHashtable @{ LogName = 'Application'; StartTime = $seen.AddSeconds(-60); Level = 2 } -ErrorAction SilentlyContinue | Where-Object Message -match 'Volt' | Select-Object -First 3 | ForEach-Object { "    log: $(("$($_.Message)" -replace '\s+', ' ').Substring(0, [Math]::Min(700, ("$($_.Message)" -replace '\s+', ' ').Length)))" }
    } else { "  DID NOT GO BACK, file is $((Get-Item $exe).VersionInfo.ProductVersion)" }
    Stop-Copies $app
    "  back:   $(Get-Rows "$app\data")"
    Remove-Item $w -Recurse -Force -ErrorAction SilentlyContinue
}
