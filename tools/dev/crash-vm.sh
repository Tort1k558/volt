#!/bin/bash
# Real blue screens and sudden ends, in a Windows that lives for an hour in a virtual machine on a Linux server of GitHub (they allow
# KVM; the Windows servers do not need to be harmed). The truth is known because this script makes them:
#   a process Windows cannot live without is ended    a machine check of the processor    an interrupt that means broken hardware
#   a driver writes at the wrong time                  the same driver gives memory back twice (NotMyFault of Microsoft, fetched when needed)
#   the power fails                                    the same once more
# Usage: crash-vm.sh <folder with report.exe> <folder for the results> [folder with the report.exe of an older Volt]. About 35 minutes.
set -u
[ "${GITHUB_ACTIONS:-}" = true ] || { echo 'This runs on the servers of GitHub only.'; exit 1; }
report=$(realpath "$1"); mkdir -p "$2"; out=$(realpath "$2")
[ -e /dev/kvm ] || { echo 'NO KVM on this server'; exit 0; }
sudo chmod 666 /dev/kvm; root=/mnt; [ -d /mnt ] && [ "$(df --output=avail /mnt | tail -1)" -gt 45000000 ] || root=$HOME
sudo mkdir -p $root/vm/{storage,data,oem}; sudo chmod -R 777 $root/vm; cp -r "$report" $root/vm/data/report; [ -n "${3:-}" ] && cp -r "$3" $root/vm/data/report-old
curl -sSfL -o $root/vm/data/fault.zip https://download.sysinternals.com/files/NotMyFault.zip || echo "NotMyFault could not be fetched"
cat > $root/vm/oem/install.bat <<'EOF'
powercfg /change standby-timeout-ac 0
powercfg /change monitor-timeout-ac 0
reg add HKLM\SYSTEM\CurrentControlSet\Control\CrashControl /v CrashDumpEnabled /t REG_DWORD /d 3 /f
reg add HKLM\SYSTEM\CurrentControlSet\Control\CrashControl /v AutoReboot /t REG_DWORD /d 1 /f
xcopy /e /i /q /y \\host.lan\Data\report C:\report
xcopy /e /i /q /y \\host.lan\Data\report-old C:\report-old
powershell -NoProfile -Command "Expand-Archive \\host.lan\Data\fault.zip C:\fault"
copy C:\OEM\step.ps1 C:\step.ps1
schtasks /create /tn step /sc onstart /ru SYSTEM /rl HIGHEST /tr "powershell -NoProfile -ExecutionPolicy Bypass -File C:\step.ps1" /f
echo installed > \\host.lan\Data\installed.txt
shutdown /r /t 5
EOF
cat > $root/vm/oem/step.ps1 <<'EOF'
# At every start of Windows: says that it is there, and does or waits for the next crash.
$n = if (Test-Path C:\n.txt) { [int](Get-Content C:\n.txt) } else { 0 }; $n++; Set-Content C:\n.txt $n; Write-VolumeCache C
Start-Sleep 90   # Windows files the crash before this one
$d = '\\host.lan\Data'; for ($i = 0; $i -lt 30 -and -not (Test-Path $d); $i++) { Start-Sleep 4 }
if ($n -eq 1) { Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public static class K { [DllImport("ntdll.dll")] public static extern int RtlAdjustPrivilege(int p, bool on, bool thread, out bool was); [DllImport("ntdll.dll")] public static extern int NtSetInformationProcess(IntPtr h, int c, ref int v, int s); }' }
Set-Content "$d\ready-$n.txt" (Get-Date -Format u)
if ($n -eq 1) { Start-Sleep 5; $was = $false; $one = 1; [K]::RtlAdjustPrivilege(20, $true, $false, [ref]$was) | Out-Null; [K]::NtSetInformationProcess([Diagnostics.Process]::GetCurrentProcess().Handle, 29, [ref]$one, 4) | Out-Null; [Diagnostics.Process]::GetCurrentProcess().Kill() }
if ($n -in 4, 5) { Start-Sleep 5; C:\fault\notmyfaultc64.exe /accepteula crash $(if ($n -eq 4) { "0x01" } else { "0x08" }) 2>&1 | Out-File "$d\fault-$n.txt" }
if ($n -ge 8) { $(foreach ($r in "report-old", "report") { if (Test-Path "C:\$r\report.exe") { "== $r"; & "C:\$r\report.exe" pc 2>&1 | ForEach-Object { "$_" } } }) | Out-File "$d\volt.txt" -Encoding utf8; New-Item -ItemType Directory "$d\dumps" -Force | Out-Null; Copy-Item C:\Windows\Minidump\*.dmp "$d\dumps" -ErrorAction SilentlyContinue; Set-Content "$d\finished.txt" ok }
EOF
docker run -d --name win --device=/dev/kvm --device=/dev/net/tun --cap-add NET_ADMIN -e VERSION=${WINDOWS:-11l} -e RAM_SIZE=6G -e CPU_CORES=4 -e DISK_SIZE=34G -e ARGUMENTS="-action panic=none" -v $root/vm/storage:/storage -v $root/vm/data:/data -v $root/vm/data:/shared -v $root/vm/oem:/oem dockurr/windows > /dev/null || { echo 'the machine did not start'; exit 0; }
began=$SECONDS
wait_for() { local until=$((SECONDS + $2)); while [ $SECONDS -lt $until ]; do [ -e "$root/vm/data/$1" ] && { echo "$1 after $((SECONDS - began)) s"; return 0; }; docker ps -q -f name=win | grep -q . || { echo 'the machine has ended'; docker logs win 2>&1 | tail -5; return 1; }; sleep 5; done; echo "$1 did not come within $2 s"; docker logs win 2>&1 | tail -8; return 1; }
monitor() { echo "host: $1"; sudo python3 - "/proc/$(docker inspect -f '{{.State.Pid}}' win)/root/run/shm/monitor.sock" "$1" <<'PY' 2>&1 | tr -cd '[:print:]\n' | tail -3
import socket, sys, time
s = socket.socket(socket.AF_UNIX); s.settimeout(4); s.connect(sys.argv[1]); time.sleep(.5); s.recv(65536); s.sendall(sys.argv[2].encode() + b'\n'); time.sleep(2); print(s.recv(65536).decode(errors='replace'))
PY
}
picture() { monitor 'screendump /storage/screen.ppm'; sudo cp $root/vm/storage/screen.ppm "$out/$1.ppm" 2>/dev/null; sudo chmod 666 "$out/$1.ppm" 2>/dev/null; }
# The power is gone: the machine is ended from outside and started again.
power_off() { docker kill win > /dev/null; sleep 3; docker start win > /dev/null; }
# After a blue screen Windows starts again by itself. In this machine it may stand still or switch off; the dump has been written by then.
next() {
    wait_for "$1" 240 && return 0
    monitor 'info status'; picture "before-$1"
    echo 'it did not start again by itself: switched off and on'; power_off; wait_for "$1" 420 && return 0
    picture "given-up-$1"; monitor 'info status'; ls -la $root/vm/data
    docker rm -f win > /dev/null; echo 'given up'; exit 0
}
wait_for installed.txt ${INSTALL:-3000} || exit 0
wait_for ready-1.txt 600 || { docker rm -f win > /dev/null; exit 0; }
docker exec win bash -c "tr '\\0' ' ' < /proc/\$(pgrep -f qemu-system | head -1)/cmdline" 2>/dev/null | grep -o -E -- '-(monitor|action|no-reboot|no-shutdown|device pvpanic)[^-]*' | head
next ready-2.txt; monitor 'mce 0 1 0xbe00000000800400 0x5 0x0 0x0'    # a process was ended by Windows itself; now an error inside of a core
next ready-3.txt; monitor 'nmi'                                      # the board reports broken hardware
next ready-4.txt                                                     # a driver reads at the wrong time
next ready-5.txt                                                     # and gives memory back twice
next ready-6.txt; power_off                                          # the power fails
next ready-7.txt; power_off
next ready-8.txt; wait_for finished.txt 300
cp -r $root/vm/data/volt.txt $root/vm/data/dumps "$out/" 2>/dev/null; echo '---- what Volt says in there'; cat "$out/volt.txt" 2>/dev/null
docker rm -f win > /dev/null; exit 0
