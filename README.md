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

## Why Volt

Most hardware tools answer "what is the number right now". Volt answers three questions a PC owner actually has:

1. **What is installed?** — CPU with caches and instruction sets, board and BIOS, memory modules with configured speed, every GPU with driver version, disks, Windows build, security state, devices and drivers with problems.
2. **What happened under load?** — press *Start recording*, play or work, come back and stop. Volt runs deterministic checks over the recording and puts events on the timeline: hardware-reported thermal limiting, low commit headroom, disk health warnings, measurement gaps, Windows hardware errors, display driver resets.
3. **Did my change help?** — record the same load again after changing a cooler, power plan or driver, and compare the two runs metric by metric, with warnings when the runs are not comparable (different duration, driver, power plan, gaps in data).

Every finding says what was observed, what to try next, and **what it does not prove**. There is no "health score", no AI guesses and no "buy more RAM" advice.

## Features

| | |
|---|---|
| **Overview** | Live CPU, GPU, memory and disk state; one button to record; 5-minute load charts. |
| **System** | Detailed inventory: CPU caches (L1/L2/L3) and instruction sets, board/BIOS, RAM modules (MT/s), GPUs and VRAM, disks and volumes, Windows, Secure Boot/VBS/HVCI, peripherals, hardware events from the Windows log. Copy as text or save as HTML. |
| **Drivers** | All installed drivers with provider, version, date and signature; devices that Windows reports as not working, with the reason. |
| **Sensors** | Every metric with current/min/avg/max, unit, source, state and time of the last value; search, favourites, up to four synchronised charts with a shared cursor. |
| **Sessions** | Recordings with events, checks, notes and zoomable charts; click an event to jump to it; Ctrl+Alt+M marks a moment even in a full-screen game. Export a self-contained HTML report or versioned JSON. |
| **Compare** | Same metrics of the same devices over two independently chosen intervals; differences in the metric's own unit; warnings about non-comparable runs. |
| **Benchmark** | CPU integer/floating-point (1 thread and all threads), SIMD FMA, memory read/write/copy/latency, L1/L2/L3 bandwidth and latency, disk sequential and 4K random (unbuffered). Median of five runs with spread, history, and the Volt Score. |
| **Stability** | CPU and RAM stress test that **verifies every result** against a reference, with time limit, temperature limit and stop on first error. |

Russian and English, light and dark theme, keyboard navigation, works at 100–200 % scaling.

| Sessions and events | Compare |
|---|---|
| ![Sessions](docs/screenshots/sessions-en.png) | ![Compare](docs/screenshots/compare-en.png) |

| Benchmark | Sensors |
|---|---|
| ![Benchmark](docs/screenshots/benchmark-en.png) | ![Sensors](docs/screenshots/sensors-en.png) |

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

Volt **never installs drivers** and never changes clocks, voltages, fan curves or BIOS settings. If you want the extended sensors, install PawnIO yourself and use *Restart as administrator* on the Overview page. When a metric is not available, Volt shows *No access* or *Not supported* — never a zero — and checks that need it are reported as *Not checked*, not as "OK".

## Honest diagnostics

| Rule | Fires when | What it does **not** claim |
|---|---|---|
| `thermal-throttle` v1 | The device itself reports thermal limiting in two consecutive polls | High temperature alone is not throttling |
| `commit-high` v1 | Commit charge ≥ 90 % of the commit limit continuously for ≥ 30 s (project heuristic) | Not advice to buy RAM, not an explanation of a freeze |
| `disk-health` v1 | Windows Storage reports *Warning* or *Unhealthy* | No failure date is predicted |
| `data-gap` v1 | No fresh data for more than three polling periods | A gap is not a broken device |

Missing samples break continuous conditions and are never replaced with zero or the previous value; chart lines break at gaps. Windows events (WHEA hardware errors, firmware CPU speed limit — Kernel-Processor-Power 37, display driver reset, disk errors, low virtual memory, sleep/resume) are placed on the same timeline. Coinciding in time is never presented as proof of cause.

## Privacy

Volt does not use the network. It never reads serial numbers, MAC or IP addresses, computer or user names, Windows keys, process command lines or paths. Exports show a preview first; your notes and marker labels are excluded unless you include them. HTML reports contain no scripts and no external resources.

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

`tools/Volt.Probe` is a console tool: `Volt.Probe.exe 15 report.md` writes a sensor coverage report, `Volt.Probe.exe bench cpu,mem,cache` runs the benchmark, `Volt.Probe.exe stress 60` runs a short stability test.

### Architecture

| Project | Responsibility |
|---|---|
| `Volt.Core` | Data model, sampler, live buffer, diagnostic rules, aggregation, comparison, localisation, trace replay. No WPF or hardware dependencies. |
| `Volt.Windows` | Windows API / PDH, LibreHardwareMonitor and Windows Storage adapters; CIM/SMBIOS inventory, drivers, event log. |
| `Volt.Storage` | SQLite with versioned migrations, batched recorder, crash recovery, HTML/JSON export and import. |
| `Volt.Bench` | Benchmark kernels and runner, Volt Score, stability test. |
| `Volt.Desktop` | WPF + MVVM UI, themes, charts, recording life cycle. |
| `tests/Volt.Tests` | Rules on positive/negative/boundary/incomplete data, storage, crash and full-disk handling, export safety, localisation parity, benchmark and stress logic. |

## Roadmap

- **0.2** — frame-time recording through PresentMon (average FPS, 1 % low with a published formula) synchronised with sensors; DPC/ISR latency by driver.
- **0.3** — more benchmarks (compression, AES, ray tracing), community result repository on GitHub (JSON, no server).
- **0.4** — GPU/VRAM stress test with error checking; SMART attribute details and self-test.
- **0.5** — battery wear report for laptops, extended storage reports.
- **1.0** — second-screen sensor panel, profiles, documented compatibility matrix.

See [docs/SPEC.md](docs/SPEC.md) for the full specification and what is intentionally out of scope (overclocking, "PC cleaning", driver installation, PSU verdicts from software sensors, cloud).

## Contributing

The most valuable contribution right now is a **sensor coverage report from your PC**: run `Volt.Probe.exe 15 report.md` (once normally, once as administrator) and attach the file to a [Hardware report](../../issues/new?template=hardware_report.yml) issue. See [CONTRIBUTING.md](CONTRIBUTING.md).

## License

Volt is licensed under the [Mozilla Public License 2.0](LICENSE). Third-party components and their licences are listed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md). Volt is not affiliated with AIDA64, FinalWire, HWiNFO or any hardware vendor; benchmark results are not calibrated against other tools.
