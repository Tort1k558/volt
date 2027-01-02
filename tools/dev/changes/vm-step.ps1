# Runs at every sign-in inside the virtual machine of vm.sh, never on a real PC: hibernation off and on, and a page file that is changed,
# used after a restart, brought back and used again.
$share = '\\host.lan\Data'; $exe = 'C:\trial\out\Volt.Tests.exe'; $file = 'C:\trial\at.txt'
if (-not (Test-Path C:\OEM)) { exit 1 }
foreach ($i in 1..60) { if (Test-Path $share) { break }; Start-Sleep 2 }
function Say($t) { "$t" | Add-Content "$share\result.txt" }
$at = if (Test-Path $file) { [int](Get-Content $file) } else { 0 }
Say "---- start $at of $((Get-CimInstance Win32_OperatingSystem).Caption)"
Start-Sleep 20
switch ($at) {
    0 { & $exe hibernation | ForEach-Object { Say $_ }; & $exe page | ForEach-Object { Say $_ }; & $exe page-set C:\trial\backup.json | ForEach-Object { Say $_ } }
    1 { & $exe page-state | ForEach-Object { Say "after the restart: $_" }; & $exe page-back C:\trial\backup.json | ForEach-Object { Say $_ } }
    2 { & $exe page-state | ForEach-Object { Say "after bringing back and a restart: $_" } }
}
Set-Content $file ($at + 1)
if ($at -ge 2) { Set-Content "$share\done.txt" done; exit }
shutdown.exe /r /t 2
