# Design check without touching the user's desktop: renders pages off-screen (no window activation) to PNG.
# Usage: snap.ps1 -Pages overview,sessions [-Demo] [-Theme dark|light] [-Lang ru] [-Width 1400 -Height 900]
param([string[]]$Pages = @('overview'), [switch]$Demo, [string]$Theme = 'dark', [string]$Lang = 'ru', [int]$Width = 1400, [int]$Height = 900, [int]$Wait = 5000, [switch]$NoBuild)
$ErrorActionPreference = 'Stop'
$env:VOLT_NO_ELEVATE = "1"
$Pages = @($Pages | ForEach-Object { $_ -split ',' } | Where-Object { $_ })
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$app = Join-Path $env:TEMP 'volt-snap'
$out = Join-Path $env:TEMP 'volt-dev-shots'
if (-not $NoBuild) { dotnet build (Join-Path $root 'src\Volt.Desktop') -c Debug -v q --nologo | Out-Null; if ($LASTEXITCODE -ne 0) { throw 'build failed' } }
New-Item -ItemType Directory -Force $out | Out-Null
robocopy (Join-Path $root 'src\Volt.Desktop\bin\Debug\net10.0-windows\win-x64') $app /E /NFL /NDL /NJH /NJS /XD data | Out-Null
Set-Content "$app\portable.txt" 'snap'
$args = @("--snapshot=`"$out`"", "--snapshot-pages=$($Pages -join ',')", "--theme=$Theme", "--lang=$Lang", "--size=$($Width)x$($Height)", "--snapshot-wait=$Wait")
if ($Demo -and -not (Test-Path "$app\data\volt.db")) { $args += '--demo' }
$p = Start-Process "$app\Volt.exe" -ArgumentList $args -PassThru -WindowStyle Hidden
if (-not $p.WaitForExit(30000 + ($Wait + 3000) * $Pages.Count)) { Stop-Process -Id $p.Id -Force; 'timeout' }
if (Test-Path "$out\error.txt") { Get-Content "$out\error.txt" -Tail 20; Remove-Item "$out\error.txt" }
$Pages | ForEach-Object { Join-Path $out "$_.png" }
