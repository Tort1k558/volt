#!/bin/bash
# Starts of a real Windows with a known cause, on a Linux server of GitHub with /dev/kvm. Installs the evaluation edition of Windows 11
# in a virtual machine (github.com/dockur/windows), lets step.ps1 restart it through its cases and keeps what Windows has written down.
# Usage: start-trial.sh <folder for the results> [minutes]
set -u
out=$(realpath -m "$1"); minutes=${2:-230}; here=$(cd "$(dirname "$0")" && pwd)
mkdir -p "$out" /tmp/vm /tmp/oem && chmod 777 "$out"
cp "$here"/* /tmp/oem/
sed -i 's/\r*$/\r/' /tmp/oem/install.bat
ls -l /dev/kvm || exit 1
docker run -d --name win --device=/dev/kvm --device=/dev/net/tun --cap-add NET_ADMIN -e VERSION=11e -e RAM_SIZE=6G -e CPU_CORES=3 -e DISK_SIZE=40G \
  -v /tmp/vm:/storage -v /tmp/oem:/oem -v "$out":/shared --stop-timeout 60 dockurr/windows || exit 1
was=fast
for ((i = 0; i < minutes * 6; i++)); do
  sleep 10
  [ -f "$out/done.txt" ] && break
  docker ps -q --filter name=win | grep -q . || { echo "the machine has ended"; docker logs --tail 40 win; break; }
  want=$(tr -d '\r\n\357\273\277' < "$out/want.txt" 2>/dev/null || echo fast)
  if [ -n "$want" ] && [ "$want" != "$was" ]; then
    # A hard disk: about 100 random requests and 90 MB a second.
    dev=$(lsblk -no MAJ:MIN,MOUNTPOINT,PKNAME "$(findmnt -no SOURCE -T /tmp/vm)" | awk '{print $1; exit}'); disk=${dev%%:*}:0
    group=/sys/fs/cgroup$(cut -d: -f3 "/proc/$(docker inspect -f '{{.State.Pid}}' win)/cgroup")
    if [ "$want" = slow ]; then line="$disk rbps=94371840 wbps=94371840 riops=110 wiops=110"; else line="$disk rbps=max wbps=max riops=max wiops=max"; fi
    echo "$line" | sudo tee "$group/io.max" > /dev/null && echo "disk $want: $(cat "$group/io.max")" || echo "the disk could not be made $want"
    was=$want
  fi
  if ((i % 30 == 0)); then echo "$((i / 6)) min: $(ls "$out" | tr '\n' ' ') $(du -sh /tmp/vm | cut -f1)"; ((i < 300)) && docker logs --tail 2 win; fi
done
docker stop -t 30 win > /dev/null 2>&1
ls "$out"
