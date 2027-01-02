#!/bin/bash
# proof: one critical process is ended; dump and log have to come back
set -u
out=$(realpath -m "$1"); minutes=${2:-60}; here=$(cd "$(dirname "$0")" && pwd)
mkdir -p "$out" /tmp/vm /tmp/oem && chmod 777 "$out"; cp "$here"/guest/* /tmp/oem/; sed -i 's/\r*$/\r/' /tmp/oem/install.bat
cat > /tmp/mon.py <<'PY'
import socket, sys, time
s = socket.socket(socket.AF_UNIX); s.settimeout(5); s.connect(sys.argv[1]); time.sleep(.3); s.recv(65536)
s.sendall(sys.argv[2].encode() + b'\n'); time.sleep(1.5); print(''.join(c for c in s.recv(65536).decode(errors='replace') if c.isprintable() or c == '\n')[-300:])
PY
cat > /tmp/png.py <<'PY'
import sys, zlib, struct
d = open(sys.argv[1], 'rb').read().split(b'\n', 3); w, h = map(int, d[1].split()); p = d[3]; c = lambda t, b: struct.pack('>I', len(b)) + t + b + struct.pack('>I', zlib.crc32(t + b))
open(sys.argv[2], 'wb').write(b'\x89PNG\r\n\x1a\n' + c(b'IHDR', struct.pack('>IIBBBBB', w, h, 8, 2, 0, 0, 0)) + c(b'IDAT', zlib.compress(b''.join(b'\0' + p[y*w*3:(y+1)*w*3] for y in range(h)))) + c(b'IEND', b''))
PY
mon() { sudo python3 /tmp/mon.py "/proc/$(docker inspect -f '{{.State.Pid}}' win)/root/dev/shm/monitor.sock" "$1" 2>&1 | tail -3; }
shot() { mon 'screendump /storage/s.ppm' > /dev/null; sudo cp /tmp/vm/s.ppm /tmp/s.ppm 2>/dev/null && sudo chmod 666 /tmp/s.ppm && python3 /tmp/png.py /tmp/s.ppm "$out/screen-$1.png" 2>/dev/null; }
docker run -d --name win --device=/dev/kvm --device=/dev/net/tun --cap-add NET_ADMIN -e VERSION=11e -e RAM_SIZE=6G -e CPU_CORES=3 -e DISK_SIZE=40G -e ARGUMENTS="-action panic=none" \
  -v /tmp/vm:/storage -v /tmp/oem:/oem -v "$out":/shared --stop-timeout 60 dockurr/windows > /dev/null || exit 1
was=""
for ((i = 0; i < minutes * 6; i++)); do
  sleep 10; [ -f "$out/done.txt" ] && { echo "done after $((i / 6)) min"; break; }
  docker ps -q --filter name=win | grep -q . || { echo "the machine has ended after $((i / 6)) min"; docker logs --tail 15 win; break; }
  now=$(ls "$out" | grep -v '^screen' | tr '\n' ' '); [ "$now" != "$was" ] && { echo "$((i / 6)) min: $now"; was=$now; }
  ((i % 12 == 0)) && shot "$(printf %03d $((i / 6)))"
done
shot end; mon 'info status'; docker stop -t 30 win > /dev/null 2>&1; ls -lR "$out" | grep -v png | head -40