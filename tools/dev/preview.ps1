# Dev preview: copies the Debug build to a portable folder and captures the given pages.
# Usage: preview.ps1 -Pages overview,system [-Demo] [-Lang ru] [-Width 1400 -Height 900]
param([string[]]$Pages = @('overview'), [switch]$Demo, [string]$Lang = 'ru', [int]$Width = 1400, [int]$Height = 900, [switch]$Fresh)
$env:VOLT_NO_ELEVATE = "1"  # tests drive the window of the process they start
$ErrorActionPreference = 'Stop'
$Pages = @($Pages | ForEach-Object { $_ -split ',' } | Where-Object { $_ })
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$app = Join-Path $env:TEMP 'volt-dev'
$out = Join-Path $env:TEMP 'volt-dev-shots'
New-Item -ItemType Directory -Force $out | Out-Null
Get-Process Volt -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$app*" } | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 500
if ($Fresh -and (Test-Path "$app\data")) { Remove-Item "$app\data" -Recurse -Force }
robocopy (Join-Path $root 'src\Volt.Desktop\bin\Debug\net10.0-windows\win-x64') $app /E /NFL /NDL /NJH /NJS /XD data | Out-Null
Set-Content "$app\portable.txt" 'dev'
if ($Demo) {
    $p = Start-Process "$app\Volt.exe" -ArgumentList "--demo --lang=$Lang" -PassThru
    Start-Sleep -Seconds 9
    Stop-Process -Id $p.Id -Force
}
foreach ($page in $Pages) {
    $p = Start-Process "$app\Volt.exe" -ArgumentList "--lang=$Lang --page=$page" -PassThru
    Start-Sleep -Seconds 9
    & powershell -ExecutionPolicy Bypass -File (Join-Path $root 'tools\shot.ps1') -Out (Join-Path $out "$page.png") -ProcessId $p.Id -Width $Width -Height $Height | Out-Null
    $p.CloseMainWindow() | Out-Null; if (-not $p.WaitForExit(15000)) { Stop-Process -Id $p.Id -Force }
    Join-Path $out "$page.png"
}
if (Test-Path "$app\data\error.log") { Get-Content "$app\data\error.log" -Tail 15 }
