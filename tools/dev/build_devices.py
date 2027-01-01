"""Names of PCI and USB devices for Volt: src/Volt.Desktop/Catalog/devices.gz.

Usage: build_devices.py <folder with pci.ids and usb.ids>
Sources: https://raw.githubusercontent.com/pciutils/pciids/master/pci.ids and
https://raw.githubusercontent.com/systemd/systemd/main/hwdb.d/usb.ids (a copy of http://www.linux-usb.org/usb.ids).
Both may be used under the 3-clause BSD licence. Subsystems and the lists of classes are left out.
"""
import gzip
import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parents[2]
out = []
for letter, name in (("P", "pci.ids"), ("U", "usb.ids")):
    for line in (pathlib.Path(sys.argv[1]) / name).read_text(encoding="utf-8", errors="replace").splitlines():
        # After the makers come other lists: "C 00  Unclassified device".
        if re.match(r"[A-Z]+ ", line) and not re.match(r"[0-9a-f]{4}  ", line):
            break
        if m := re.fullmatch(r"(\t?)([0-9a-f]{4})  (.+)", line):
            text = re.sub(r"[\x00-\x1f]", " ", m[3]).strip()
            out.append(f"{m[1] or letter}{m[2].upper()} {text}")
data = gzip.compress(("\n".join(out) + "\n").encode("utf-8"), 9, mtime=0)
(ROOT / "src/Volt.Desktop/Catalog/devices.gz").write_bytes(data)
print(len(out), "names,", len(data), "bytes")
