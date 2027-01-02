#!/bin/bash
# What servers cannot do: hibernation, and a page file across a restart. Windows 11 (evaluation) in a virtual machine on a Linux server of
# GitHub, as in tools/dev/start. About 25 minutes. Usage: vm.sh <folder with the built trial program> <folder for the result>
set -u
here=$(cd "$(dirname "$0")" && pwd); out=$(realpath -m "$2"); mkdir -p "$out" /tmp/vm /tmp/oem && chmod 777 "$out"
cp -r "$1" /tmp/oem/out; cp "$here/vm-step.ps1" /tmp/oem/
printf '%s\r\n' '@echo off' 'mkdir C:\trial' 'xcopy /e /i /y C:\OEM\out C:\trial\out' 'copy C:\OEM\vm-step.ps1 C:\trial\' \
  'schtasks /create /f /tn VoltTrial /sc onlogon /rl highest /tr "powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File C:\trial\vm-step.ps1"' 'shutdown /r /t 20' > /tmp/oem/install.bat
docker run -d --name win --device=/dev/kvm --device=/dev/net/tun --cap-add NET_ADMIN -e VERSION=11e -e RAM_SIZE=6G -e CPU_CORES=3 -e DISK_SIZE=64G \
  -e ARGUMENTS="-global ICH9-LPC.disable_s3=0 -global ICH9-LPC.disable_s4=0" -v /tmp/vm:/storage -v /tmp/oem:/oem -v "$out":/shared --stop-timeout 60 dockurr/windows || exit 1
for ((i = 0; i < 300; i++)); do sleep 10; [ -f "$out/done.txt" ] && break; docker ps -q --filter name=win | grep -q . || { docker logs --tail 20 win; break; }; done
docker stop -t 30 win > /dev/null 2>&1; cat "$out/result.txt" 2> /dev/null || echo 'no result'
