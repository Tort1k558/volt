# Opens every page of a built Volt without a window and fails when one of them cannot be drawn. Used by CI.
# Usage: pages.ps1 -Volt <folder with Volt.exe> -Out <folder for the pictures> [-Lang en]
param([Parameter(Mandatory)][string]$Volt, [Parameter(Mandatory)][string]$Out, [string]$Lang = 'en')
$pages = 'overview,health,sessions,compare,games,crashes,system,sensors,disks,drivers,overlay,stress,memory,overclock,benchmark,latency,diskspeed,dpc,space,cleaner,recovery,optimization,settings'
$work = Join-Path ([IO.Path]::GetTempPath()) "volt-pages-$Lang"; Remove-Item $work, $Out -Recurse -Force -ErrorAction SilentlyContinue
Copy-Item $Volt $work -Recurse; Set-Content "$work\portable.txt" ''; $env:VOLT_NO_ELEVATE = '1'
$p = Start-Process "$work\Volt.exe" -ArgumentList "--snapshot=$Out", "--snapshot-pages=$pages", '--snapshot-wait=800', "--lang=$Lang", '--size=1200x800' -PassThru -WindowStyle Hidden
if (-not $p.WaitForExit(300000)) { Stop-Process -Id $p.Id -Force; Write-Error 'Volt did not end within 5 minutes.'; exit 1 }
if (Test-Path "$Out\error.txt") { Get-Content "$Out\error.txt" -TotalCount 20; exit 1 }
$missing = $pages.Split(',') | Where-Object { -not (Test-Path "$Out\$_.png") }
if ($missing) { "No picture of: $($missing -join ', ')"; exit 1 }
# The Del key: nothing in the boxes for names and filters, a question in the list, and only the selected recording goes.
$p = Start-Process "$work\Volt.exe" -ArgumentList "--snapshot=$Out\delete", '--snapshot-pages=sessions', '--demo', '--snapshot-delete', '--snapshot-wait=500', "--lang=$Lang", '--size=1200x800' -PassThru -WindowStyle Hidden
if (-not $p.WaitForExit(120000)) { Stop-Process -Id $p.Id -Force; 'The Del key: no answer.'; exit 1 }
$said = @(Get-Content "$Out\delete\delete.txt", "$Out\delete\error.txt" -ErrorAction SilentlyContinue); $said
$boxes = @($said | Where-Object { $_ -like 'box:*' })
if ($boxes.Count -lt 2 -or ($boxes | Where-Object { $_ -ne 'box: asked 0, left 2, selected one there' }) -or $said[-2] -ne 'list, no: asked 1, left 2, selected one there' -or $said[-1] -ne 'list, yes: asked 1, left 1, selected one gone') { 'The Del key does something else.'; exit 1 }
"All $($pages.Split(',').Count) pages drawn ($Lang)."