#!/bin/bash
# A PC whose truth is known because we made it: Windows 11 (evaluation) in a virtual machine on a Linux server of GitHub, with a memory
# module that is rated for 3200 and runs at 2666, and three equal NVMe drives of which one is sound, one fails and one is only hot.
# About 30 minutes. Usage: vm.sh <folder with the built program of pc-truth.ps1> <folder for the result>
set -u
out=$(realpath -m "$2"); mkdir -p "$out" /tmp/vm /tmp/oem && chmod 777 "$out"; cp -r "$1" /tmp/oem/out
printf '%s\r\n' '@echo off' 'mkdir C:\trial' 'xcopy /e /i /y C:\OEM\out C:\trial\out' 'copy C:\OEM\step.cmd C:\trial\' 'schtasks /create /f /tn VoltTrial /sc onlogon /rl highest /tr C:\trial\step.cmd' 'shutdown /s /t 20' > /tmp/oem/install.bat
printf '%s\r\n' '@echo off' 'ping -n 45 127.0.0.1 > nul' 'C:\trial\out\Volt.Tests.exe show > C:\trial\r.txt 2>&1' 'copy C:\trial\r.txt \\host.lan\Data\result.txt' 'echo done > \\host.lan\Data\done.txt' > /tmp/oem/step.cmd
start() { docker run -d --name win --device=/dev/kvm --device=/dev/net/tun --cap-add NET_ADMIN -e VERSION=11e -e RAM_SIZE=6G -e CPU_CORES=3 -e DISK_SIZE=64G \
  -e ARGUMENTS="$1" -v /tmp/vm:/storage -v /tmp/oem:/oem -v "$out":/shared --stop-timeout 60 dockurr/windows > /dev/null 2>&1; }
running() { docker ps -q --filter name=win | grep -q .; }
# First without the extra drives: the setup of Windows would take one of them for its own.
start '' || exit 1; echo "setup begins $(date +%T)"
for ((i = 0; i < 200; i++)); do sleep 10; running || break; done
running && { echo 'setup did not end'; docker logs --tail 15 win; docker stop -t 20 win > /dev/null 2>&1; exit 1; }
docker rm win > /dev/null; echo "set up $(date +%T)"
nvme=""; for n in 1:0 2:4 3:2; do i=${n%:*}; truncate -s "${i}G" "/tmp/vm/nv$i.raw"; nvme="$nvme -drive file=/storage/nv$i.raw,format=raw,if=none,id=nv$i -device nvme,drive=nv$i,serial=T$i,smart_critical_warning=${n#*:}"; done
start "-smbios type=17,loc_pfx=DIMM,bank=BANK,manufacturer=Kingston,part=KF432C16BB/8,speed=2666$nvme" || exit 1
for ((i = 0; i < 60; i++)); do sleep 10; [ -f "$out/done.txt" ] && break; running || break; done
cat "$out/result.txt" 2> /dev/null || { echo 'no result'; docker logs --tail 15 win; }
docker stop -t 30 win > /dev/null 2>&1
