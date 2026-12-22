<p align="center"><img src="docs/logo.png" width="96" alt="Volt logo"></p>

<h1 align="center">Volt</h1>

<p align="center">
  <b>Free, open-source hardware diagnostics for Windows 11.</b><br>
  System information, sensors, load recordings with honest diagnostics, before/after comparison, benchmarks and a stability test — in one small app with no accounts, no ads and no telemetry.
</p>

<p align="center">
  <a href="../../releases/latest"><b>Download</b></a> ·
  <a href="README.ru.md">Русский</a> ·
  <a href="docs/SPEC.md">Specification</a> ·
  <a href="docs/BENCHMARKS.md">Benchmark method</a> ·
  <a href="docs/SENSOR_COVERAGE.md">Tested hardware</a>
</p>

<p align="center">
  <a href="../../actions/workflows/ci.yml"><img alt="CI" src="../../actions/workflows/ci.yml/badge.svg"></a>
  <img alt="License: MPL-2.0" src="https://img.shields.io/badge/license-MPL--2.0-blue">
  <img alt="Platform: Windows 11 x64" src="https://img.shields.io/badge/platform-Windows%2011%20x64-informational">
  <img alt="Status: alpha" src="https://img.shields.io/badge/status-alpha-orange">
</p>

![Overview](docs/screenshots/overview-en.png)

> **How do I…?** Step-by-step scenarios: [task guide](docs/GUIDE.md) ([на русском](docs/GUIDE.ru.md)).

## Why Volt

Most hardware tools answer "what is the number right now". Volt answers three questions a PC owner actually has:

1. **What is installed?** — CPU with caches and instruction sets, board and BIOS, memory modules with configured speed, every GPU with driver version, disks, Windows build, security state, devices and drivers with problems.
2. **What happened under load?** — press *Start recording*, play or work, come back and stop. Volt runs deterministic checks over the recording and puts events on the timeline: hardware-reported thermal limiting, low commit headroom, disk health warnings, measurement gaps, Windows hardware errors, display driver resets.
3. **Did my change help?** — record the same load again after changing a cooler, power plan or driver, and compare the two runs metric by metric, with warnings when the runs are not comparable (different duration, driver, power plan, gaps in data).

Every finding says what was observed, what to try next, and **what it does not prove**. There is no "health score", no AI guesses and no "buy more RAM" advice.

## Features

**Monitoring**

| | |
|---|---|
| **Overview** | Dashboard of CPU, GPU, memory and disks; one button to record; live charts; *Save last 5/30 min* from the rolling background recording. |
| **Sensors** | Every metric with current/min/avg/max, unit, source, state; search, favourites, synchronised charts. |
| **Sessions** | Recordings with events, checks and zoomable charts in tabs; **Frames** tab with average FPS, 1 % / 0.1 % low, frame-time chart and stutters; export HTML / JSON / CSV. |
| **Games** | History per game: average FPS, 1 % / 0.1 % low, stutters, trend, compare with the previous run; **per-game rules** for recording and the overlay. |
| **Compare** | Two intervals of the same metrics, with warnings when runs are not comparable — including **changed, added or removed drivers**. |
| **Overlay** | Ctrl+Alt+O: click-through FPS / frame time / temperatures and a frame-time graph over borderless and windowed games; corner, size and opacity are adjustable. |
| **Panel** | Large tiles for a second monitor or a screen in the case; double-click for full screen. |
| **Tray** | CPU temperature in the notification area, alerts for high temperatures, WHEA errors, driver resets and disk warnings, plus **your own alerts on any sensor**; optional start with Windows (also elevated, without a UAC prompt). |

**Tests**

| | |
|---|---|
| **Benchmark** | CPU (integer, floating point, SIMD), applications (zlib, AES-256-GCM, SHA-256, sorting, ray tracing), memory, L1/L2/L3, **GPU** (FP32, VRAM bandwidth, PCIe transfers via Direct3D 11 compute), disks. Median of five runs, history, Volt Score, **community comparison**. |
| **Latency** | Memory/cache latency curve from 4 KB to 512 MB with L1/L2/L3 marks; **core-to-core latency matrix**; **DPC/ISR latency per driver** (kernel ETW, as LatencyMon). |
| **Stability** | CPU + RAM stress test that verifies every result; **GPU compute + video memory test** that compares every pass bit for bit; **everything at once** with a recording to check the power supply and cooling. Six ready-made checks with one start button and a verdict with the next step. Time and temperature limits, stop on first error. |

**System**

| | |
|---|---|
| **Overclocking** | **Weak link** (mixed memory kits, modules above/below their rated speed, single channel, what limits FPS in recorded games); **MemTest-style RAM test** inside Windows (6 algorithms, all cores, flipped-bit statistics) and rated module speeds from part numbers; **AMD graphics card tuning** through the driver (power limit, clock, voltage, video memory, undervolt, reset). |
| **Disk space** | **Helper** for a full system drive: recognises AI models, Docker and WSL disks, the page and hibernation files, Steam and developer caches, and offers a fitting action (verified move to another drive with a link and a way back, compacting, turning off). **Folder map**: a real tree with nested tiles, largest files, long untouched folders. |
| **Blue screen investigation** | Suspects with evidence from stop codes, their documented parameters and the PC's configuration, an ordered plan, and whether a change helped. |
| **Health check** | Memory below its rated speed (XMP/EXPO off), single channel or modules in one channel, mixed kits; GPU PCIe link and **Resizable BAR (SAM)**, HAGS, Game Mode; monitor refresh rate; power plan; **Windows start time and the programs that slow it**; pending restart; free space, page file; device problems, old GPU driver, temperatures. Masonry cards, one-file HTML PC report. |
| **System** | **Change history** (BIOS, memory, GPU driver, disks, Windows, drivers and installed updates over time) and inventory in tabs: CPU with caches and instructions, board/BIOS, RAM modules, GPUs, disks, Windows, security, battery wear, devices, hardware events. |
| **Disks** | Start the drive's own short/extended self-test and read the result; NVMe health log (wear, TB written, media errors, unsafe shutdowns), SATA SMART table with thresholds, Windows reliability counters. |
| **Drivers** | **Driver updates** from the Microsoft catalog (search, install the selected ones after a restore point; a policy block of Windows Update is lifted only for the operation); link to the graphics vendor drivers; All drivers with provider, version, date and signature; devices with problem codes. |
| **Blue screens** | Stop codes from the Windows log and minidumps with the **probable driver** (faulting address / crashing stack), the most frequent codes and an honest hint; **program and game crashes** by faulting module with a hint when the graphics driver is at fault. |
| **Optimization** | **"Security — at your own risk"** group (turn off Defender, Memory integrity, VBS, SmartScreen, UAC prompt, pause updates — all reversible); Reversible Windows settings in groups (games: Game Bar recording, Game Mode, windowed-game optimisations, HAGS, mouse acceleration; power plan, hibernation, Fast Startup; interface; privacy), a short list of services that are safe to switch off, startup programs (the same switch as Task Manager), page file with a recommendation from your recorded peak commit, restore point, TRIM, component cleanup. Every change is journaled and can be undone; a *What Volt does not do* tab lists the myths it refuses (registry cleaning, disabling Defender/updates/page file, network "accelerators"). |
| **Cleanup** | Temporary files, error reports, thumbnail, browser and shader caches, old update downloads, Recycle Bin — **analysed and shown before deletion**; never the registry, Prefetch, cookies, passwords or history. |

**Automation**: rolling background recording that survives crashes as a "Before the crash" session, automatic recording when a game from Steam/Epic/GOG/Xbox/EA/Ubisoft/Battle.net/Riot starts, and `volt-cli` (record to CSV/JSON, Prometheus exporter, benchmarks, stress, latency, DPC, SMART, minidumps).

Search everything with Ctrl+K, one-click PC report (HTML) for forums and support. Russian and English, light and dark theme, grouped navigation, keyboard friendly, 100–200 % scaling.

| Sessions and events | Health check |
|---|---|
| ![Sessions](docs/screenshots/sessions-en.png) | ![Health](docs/screenshots/health-en.png) |

| Games | Compare (frames) |
|---|---|
| ![Games](docs/screenshots/games-en.png) | ![Compare](docs/screenshots/compare-en.png) |

| Latency | Blue screens |
|---|---|
| ![Latency](docs/screenshots/latency-en.png) | ![Crashes](docs/screenshots/crashes-en.png) |

| Benchmark | Optimization |
|---|---|
| ![Benchmark](docs/screenshots/benchmark-en.png) | ![Optimization](docs/screenshots/optimization-en.png) |

## Get started

1. Download `Volt-<version>-win-x64.zip` from [Releases](../../releases/latest) and check its SHA-256 against the `.sha256` file.
2. Unzip anywhere and run `Volt.exe`. No installer, no .NET runtime to install, no administrator rights needed.
3. Want to look around first? *Settings → Load demo sessions* adds two synthetic recordings ("before" and "after" a cooler change).

Recordings are stored in `%LOCALAPPDATA%\Volt`. To keep everything next to the program (USB stick), create an empty file named `portable.txt` beside `Volt.exe`.

> Windows SmartScreen may warn about an unknown publisher because releases are not code-signed yet. The source code and the build workflow are public, and every release has a SHA-256 checksum.

### Sensor access: two modes

| Mode | What works |
|---|---|
| **Normal user (default)** | CPU load per thread and effective frequency, firmware performance limit, physical memory and commit charge, GPU load/temperatures/hot spot/power/VRAM/fan through the vendor API (verified so far on AMD Radeon RX 6700 XT — see [tested hardware](docs/SENSOR_COVERAGE.md)), disk health, ACPI thermal zones and their throttling flag (mostly laptops), Windows hardware events, all inventory, benchmarks and the stability test. |
| **Administrator + [PawnIO](https://pawnio.eu) driver** | Additionally CPU package temperature, power and voltages, per-core clocks, motherboard temperatures and fans (through LibreHardwareMonitor). |

Volt changes nothing on its own. Driver updates, Windows settings and AMD graphics card tuning are applied **only when you choose and confirm them**; it never changes CPU voltages or BIOS settings and never installs the PawnIO sensor driver. If you want the extended sensors, install PawnIO yourself and use *Restart as administrator* on the Overview page. When a metric is not available, Volt shows *No access* or *Not supported* — never a zero — and checks that need it are reported as *Not checked*, not as "OK".

## Honest diagnostics

| Rule | Fires when | What it does **not** claim |
|---|---|---|
| `thermal-throttle` v1 | The device itself reports thermal limiting in two consecutive polls | High temperature alone is not throttling |
| `below-base-clock` v1 | Effective CPU clock more than 5 % below the rated base clock for ≥ 10 s at ≥ 80 % load | Why it was low |
| `gpu-power-limit` v1 | GPU at ≥ 90 % load sits at its session power ceiling while the clock is ≥ 10 % below its best, ≥ 10 s (information) | That the official limit was reached |
| `implausible-sensor` v1 | A sensor reports values outside physical limits (e.g. 255 °C, 60 000 RPM) | That values inside the range are correct |
| `frozen-sensor` v1 | A CPU/GPU temperature, clock or power value unchanged for ≥ 5 min while its load swings ≥ 30 points (information) | That the sensor is broken |
| `cpu-perf-limit` v1 | Windows reports the CPU held below 90 % of its maximum performance for ≥ 10 s while load ≥ 50 % | Which limit (thermal, power, current) is not known |
| `temp-high` v1 | CPU ≥ 95 °C, GPU hot spot ≥ 105 °C, GPU ≥ 90 °C or drive ≥ 70 °C for ≥ 10 s | Not proof of throttling or damage |
| `commit-high` v1 | Commit charge ≥ 90 % of the commit limit for ≥ 30 s (project heuristic) | Not advice to buy RAM |
| `frame-stutter` v1 | A frame takes ≥ 2.5 × the median frame time and ≥ 40 ms | Says when, not why |
| `disk-health` v1 | Windows Storage reports *Warning* or *Unhealthy* | No failure date is predicted |
| `network-loss` v1 | ≥ 5 % of pings lost for ≥ 10 s (only if a ping host is set) | The loss can be anywhere on the route |
| `data-gap` v1 | No fresh data for more than three polling periods | A gap is not a broken device |

Missing samples break continuous conditions and are never replaced with zero; chart lines break at gaps. Windows events (WHEA hardware errors, firmware CPU speed limit, display driver reset, disk errors, low virtual memory, sleep/resume) are placed on the same timeline. Coinciding in time is never presented as proof of cause. FPS formulas: average = 1000 / mean frame time, 1 % low = 1000 / 99th percentile, 0.1 % low = 1000 / 99.9th percentile (nearest rank).

## Privacy

Volt does not use the network on its own. Three features go online **only when you ask**: *Check for updates* (reads the GitHub release list), *Load community results* (downloads a public JSON file) and the optional ping host. Sharing a benchmark result opens a pre-filled GitHub issue in your browser that you review and submit yourself. Volt never reads serial numbers, MAC or IP addresses, computer or user names, Windows keys, process command lines or paths; game detection keeps only the executable name. HTML reports contain no scripts and no external resources.

## Building from source

Requirements: Windows 10/11 x64, [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
git clone https://github.com/Tort1k558/volt.git
cd volt
dotnet restore --locked-mode
dotnet build -c Release
dotnet test -c Release
dotnet run --project src/Volt.Desktop -c Release
# portable ZIP + SHA-256 into .\artifacts
powershell -ExecutionPolicy Bypass -File build/publish.ps1 -Version 0.1.0-alpha.1
```

`volt-cli.exe` ships as a separate `volt-cli-<version>-win-x64.zip` on the release page (source in `tools/Volt.Probe`): `volt-cli help` lists the commands — sensor coverage report, `record --seconds 60 --out run.csv`, `serve --port 9183` (Prometheus at `http://127.0.0.1:9183/metrics`), `bench cpu,cpux,mem,cache,gpu`, `latency`, `stress`, `gpustress`, `dpc`, `disks`, `crash <folder>`.

Frame capture uses [Intel PresentMon](https://github.com/GameTechDev/PresentMon) (MIT), downloaded by `build/fetch-presentmon.ps1` with a pinned SHA-256. It needs administrator rights or membership in *Performance Log Users*.

### Architecture

| Project | Responsibility |
|---|---|
| `Volt.Core` | Data model, sampler, live buffer, diagnostic rules, aggregation, comparison, localisation, trace replay. No WPF or hardware dependencies. |
| `Volt.Windows` | Windows API / PDH, LibreHardwareMonitor, Windows Storage, PresentMon and ping sources; inventory, drivers, event log, SMART/NVMe, PCIe link, health check, minidump analysis, DPC/ISR (ETW), cleanup. |
| `Volt.Storage` | SQLite with versioned migrations, batched recorder, crash recovery, HTML/JSON export and import. |
| `Volt.Bench` | CPU/memory/cache/disk/application benchmarks, latency probes, Volt Score, stability test. |
| `Volt.Gpu` | Direct3D 11 compute: GPU benchmarks and GPU/VRAM stability test (Vortice, MIT). |
| `Volt.Desktop` | WPF + MVVM UI, themes, charts, recording life cycle. |
| `tests/Volt.Tests` | Rules on positive/negative/boundary/incomplete data, storage, crash and full-disk handling, export safety, localisation parity, benchmark and stress logic. |

## Roadmap

- **Next** — stutter causes in game recordings, in-app update, before/after measurement of settings.
- **Later** — CPU power limits (PPT/TDC/EDC), AGESA version, SSD endurance (TBW), Vulkan/D3D12 GPU tests.
- **1.0** — signed releases, documented compatibility matrix from community reports.

See [docs/SPEC.md](docs/SPEC.md) for the full specification and what is intentionally out of scope (CPU voltage changes from Windows, registry "cleaning", PSU verdicts from software sensors, cloud).

## Contributing

The most valuable contribution right now is a **sensor coverage report from your PC**: run `Volt.Probe.exe 15 report.md` (once normally, once as administrator) and attach the file to a [Hardware report](../../issues/new?template=hardware_report.yml) issue. See [CONTRIBUTING.md](CONTRIBUTING.md).

## License

Volt is licensed under the [Mozilla Public License 2.0](LICENSE). Third-party components and their licences are listed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md). Volt is not affiliated with AIDA64, FinalWire, HWiNFO or any hardware vendor; benchmark results are not calibrated against other tools.
