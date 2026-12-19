# Tested hardware and sensor coverage

Volt declares support only for configurations someone has actually checked. Untested CPUs, GPUs and boards
may work through LibreHardwareMonitor, but they are not listed as supported until a report confirms it.
Please send yours: [Hardware report](../../../issues/new?template=hardware_report.yml).

Legend: ✅ read with valid values · 🔒 needs administrator + PawnIO · — not provided by the hardware/source.

## Configuration 1 — AMD Ryzen 5 3600 + Radeon RX 6700 XT (reference machine)

Windows 11 Pro 24H2 (26100.8457), ASUS PRIME B450M-K (BIOS 4622), 24 GB DDR4-3200, GPU driver 32.0.21045.29003,
disks: NVMe PCIe 3.0 (ARDOR GAMING 512 GB), SATA SSD (WD Green 240 GB), SATA HDD (HGST 500 GB).
Volt 0.1.0-alpha.1, LibreHardwareMonitorLib 0.9.6, PawnIO from pawnio.eu. Checked 2026-12-20.

| Area | Metric | Normal user | Admin + PawnIO | Source |
|---|---|---|---|---|
| CPU | Total and per-thread load | ✅ | ✅ | Windows API |
| CPU | Effective average frequency, firmware performance limit | ✅ | ✅ | Windows performance counters |
| CPU | Package temperature (Tctl/Tdie), CCD temperature | 🔒 | ✅ | LibreHardwareMonitor (SMU) |
| CPU | Package and per-core power, core/SoC voltage, per-core clocks, TDC/EDC, fabric/memory clock | 🔒 | ✅ | LibreHardwareMonitor |
| CPU | Hardware thermal-throttling flag | — | — | not exposed for this CPU → `thermal-throttle` is *Not checked* |
| GPU | Core load, D3D 3D load, core/memory clocks, core and hot-spot temperature, package power, VRAM used/total, fan | ✅ | ✅ | LibreHardwareMonitor (AMD ADL) |
| Memory | Available/used/total physical memory, commit charge and limit | ✅ | ✅ | Windows API |
| Board | 9 voltages, 6 temperatures, 2 fans (Nuvoton Super I/O) | 🔒 | ✅ | LibreHardwareMonitor |
| Disks | Health status (all 3) | ✅ | ✅ | Windows Storage |
| Disks | Temperature, life / percentage used, NVMe spare | 🔒 | ✅ | LibreHardwareMonitor (DiskInfoToolkit) |
| Inventory | CPU caches and features, board/BIOS, RAM modules with MT/s, GPU and driver, disks, OS, security | ✅ | ✅ | CIM/SMBIOS, registry, CPUID |
| Events | WHEA, Kernel-Processor-Power 37, display driver reset, disk, low memory, sleep/resume | ✅ | ✅ | Windows System log |

Metrics: 67 as normal user (37 with data), 104 with administrator rights and PawnIO.
Poll time: about 17 ms per poll as normal user, about 86 ms (max 225 ms) with PawnIO.

### Resource budget

Release build (self-contained), recording at 1 s with the Overview page open, normal user, after a 10-minute
warm-up, measured over the next 10 minutes (`tools/perf-budget.ps1`):

| | Result | Target |
|---|---|---|
| Average CPU use of Volt | **0.13 %** of the whole machine (12 threads) | ≤ 2 % |
| Working set | **236 MB** average, 244 MB peak | ≤ 250 MB |
| Recording integrity | 1203 polls in 1202 s, no gaps, no false zeros | — |
| Database growth | ≈ 2.4 MB for 20 minutes | — |

Not measured yet: the same with administrator rights and PawnIO (more sensors, slower polls).

### Verified behaviour

* 20-minute recording at 1 s, reopened after restart, analysed (all four checks ran).
* Recording started and stopped through the UI; session analysed; Windows events attached.
* Crash recovery, full-disk stop, unavailable sensors, missing values and sleep gaps — automated tests
  (`tests/Volt.Tests`) plus manual check of a session with simulated gaps (demo data).
* Benchmark: repeat runs within ±2 % per category; stability test 15 s CPU + 7 GB RAM without errors and with an
  injected fault detected (tests).

## Not yet verified

* **Intel CPUs** — no report yet. Hardware thermal-throttling flags on Intel are not read in 0.1.
* **NVIDIA and Intel GPUs** — no report yet.
* Laptops (ACPI thermal zones, battery) — code path exists, not checked on real hardware.
* 60-minute recordings, real sleep/resume during recording, scaling at 150 % and 200 % on a real display
  (layout checked at the equivalent window size).
