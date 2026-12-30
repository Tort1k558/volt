"""Rebuild the redistributable, offline reference tables from pinned source files (see Catalog/NOTICE.md)."""
import csv
import hashlib
import json
from pathlib import Path
import re
import sys

source = Path(sys.argv[1])
target = Path(__file__).resolve().parents[2] / "src/Volt.Desktop/Catalog"


def data(name, checksum):
    raw = (source / name).read_bytes()
    if hashlib.sha256(raw).hexdigest() != checksum:
        raise ValueError(f"{name}: unexpected source version")
    return raw.decode("utf-8-sig")


def clean(value):
    return re.sub(r"\s+", " ", str(value or "").replace("\ufffd", "").replace("™", "").replace("®", "")).strip()


def write(name, rows):
    with (target / name).open("w", encoding="utf-8", newline="\n") as out:
        for record in rows:
            fields = {k: clean(v) for k, v in record.items() if clean(v) not in ("", "-", "N/A")}
            if fields.get("name") and len(fields) > 3:
                print(json.dumps(fields, ensure_ascii=False, separators=(",", ":")), file=out)


def limit(*told):
    """Highest temperature the maker allows inside of the processor. Only a single plain number; several (one per socket) are no answer."""
    for value in told:
        if match := re.fullmatch(r"(\d+)(?:\.\d+)?\s*°?\s*C?", clean(value)):
            return match[1] if 60 <= int(match[1]) <= 115 else None
    return None


def cpus():
    amd = data("amd-cpus.csv", "58e1c1f65f2cfd9a4077ba8cc2b9bbc5c2826913410afd840e261d32d9d27683")
    intel = data("intel-cpus.csv", "516e0c96474cd5731c00ea7b0f416f8914c034eedff2f11b75d706233f45cf7a")
    for x in csv.DictReader(amd.splitlines()):
        yield dict(name=x["Name"], vendor="AMD", code=x["Former Codename"], process=x["Processor Technology for CPU Cores"],
                   socket=x["CPU Socket"], base=x["Base Clock"], boost=x["Max. Boost Clock"].replace("Up to ", ""),
                   tdp=x["Default TDP"], memory=x["System Memory Specification"], channels=x["Memory Channels"],
                   pcie=x["PCI Express® Version"] if "PCI Express® Version" in x else x.get("PCI Express\ufffd Version"),
                   graphics=x["Graphics Model"],
                   # Before Ryzen the number means something else than what the sensors of these processors tell.
                   limit=limit(x["Max. Operating Temperature (Tjmax)"]) if re.search("Ryzen|EPYC|Threadripper", x["Name"]) else None)
    for x in csv.DictReader(intel.splitlines()):
        yield dict(name=x["CpuName"], vendor="Intel", code=x["Code Name"].replace("Products formerly ", ""),
                   process=x["CPU Lithography"] or x["Lithography"], socket=x["Sockets Supported"],
                   base=x["Processor Base Frequency"] or x["Performance-core Base Frequency"],
                   boost=x["Max Turbo Frequency"], tdp=x["TDP"], pbp=x["Processor Base Power"], mtp=x["Maximum Turbo Power"],
                   memory=x.get("Memory Types"), channels=x.get("Max # of Memory Channels"), pcie=x.get("PCI Express Revision"),
                   limit=limit(x["TJUNCTION"], x["Max Operating Temperature"]))


def gpus():
    fields = ("name vendor gpuName architecture processSize memoryType memorySize memoryBus memoryBandwidth "
              "baseClock boostClock memoryClock shaders tmus rops rtCores tdp busInterface directX vulkan openGL").split()
    gpu = data("all-gpus.json", "43a85e8a8963ededd5ca9551e57412d61b351b0adb09c4cda4a751d4ace434f6")
    for entry in json.loads(gpu):
        yield {key: entry[key] for key in fields if entry.get(key)}


write("cpu.jsonl", cpus())
write("gpu.jsonl", gpus())
