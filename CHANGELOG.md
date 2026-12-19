# Changelog

All notable changes are listed here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/);
versions follow [Semantic Versioning](https://semver.org/).

## [0.1.0-alpha.1] — 2026-12-20

First public alpha.

### Added
- Overview with live CPU, GPU, memory and disk state and one-button recording.
- System inventory: CPU caches and instruction sets, board and BIOS, memory modules with configured speed,
  GPUs and VRAM with driver versions, disks and volumes, Windows build, Secure Boot/VBS/HVCI, peripherals,
  hardware events from the Windows System log. Copy as text, save as HTML.
- Drivers page: installed drivers with provider, version, date and signature; devices with problem codes.
- Sensors page: all metrics with current/min/avg/max, unit, source, state, last value time; search,
  favourites, up to four synchronised charts.
- Session recording to SQLite in batches (every 2 s), crash recovery (interrupted sessions keep their data),
  automatic stop on low disk space without touching earlier sessions, sleep shown as a gap.
- Deterministic diagnostic rules: `thermal-throttle`, `commit-high`, `disk-health`, `data-gap` (all v1) and
  Windows hardware events on the session timeline; "Not checked" when required data is missing.
- Markers during recording (Ctrl+M, global Ctrl+Alt+M).
- Comparison of two sessions over independent intervals with warnings about non-comparable runs.
- Self-contained HTML report and versioned JSON export with preview; JSON import and replay.
- Benchmark (method v1): CPU integer and floating point, SIMD FMA, memory bandwidth and latency, L1/L2/L3,
  disk sequential and 4K random; Volt Score (formula v1); history.
- Stability test for CPU and RAM with result verification, time and temperature limits.
- Russian and English UI, light and dark theme, compact navigation for small windows.
- `Volt.Probe` console tool for sensor coverage reports, benchmarks and stress runs.

### Known limitations
- Without administrator rights and the PawnIO driver, CPU temperature, power, voltages and motherboard fans
  are not available, so `thermal-throttle` is usually *Not checked* on desktops.
- Verified only on one configuration so far (AMD Ryzen 5 3600 + Radeon RX 6700 XT). Intel CPUs and NVIDIA GPUs
  are untested and therefore not declared supported.
- Releases are not code-signed yet; SmartScreen may warn.

[0.1.0-alpha.1]: ../../releases/tag/v0.1.0-alpha.1
