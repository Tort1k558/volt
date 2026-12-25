<p align="center"><img src="docs/logo.png" width="104" alt="Volt logo"></p>

<h1 align="center">Volt</h1>

<p align="center">
  <b>Find out why your PC runs slow, overheats or crashes — and whether your fix helped.</b><br>
  Free, open-source hardware diagnostics for Windows 11. No ads, no account, no telemetry.
</p>

<p align="center">
  <a href="../../releases"><b>⬇ Download</b></a> &nbsp;·&nbsp;
  <a href="docs/GUIDE.md">How do I…?</a> &nbsp;·&nbsp;
  <a href="docs/FEATURES.md">All features</a> &nbsp;·&nbsp;
  <a href="README.ru.md">Русский</a>
</p>

<p align="center">
  <a href="../../actions/workflows/ci.yml"><img alt="CI" src="../../actions/workflows/ci.yml/badge.svg"></a>
  <a href="../../releases"><img alt="Release" src="https://img.shields.io/github/v/release/Tort1k558/volt?include_prereleases&label=release&color=8b5cf6"></a>
  <img alt="Windows 11 x64" src="https://img.shields.io/badge/Windows%2011-x64-0b5cc4">
  <img alt="License: MPL-2.0" src="https://img.shields.io/badge/license-MPL--2.0-1e8a47">
</p>

![Volt overview: processor, graphics, memory and drives](docs/screenshots/overview-en.png)

Most hardware tools show numbers and leave the conclusions to you. Volt records what happened, points at the likely cause, says what to try next — and tells you plainly what it **cannot** prove.

## What it does

### Investigates blue screens
Not a list of codes but a plan: the main suspect, the evidence, and what to check first. Mark a step as done and Volt tracks whether the crashes really stopped. Sudden stops without a blue screen are listed too, and next to a crash you see temperatures, load, memory and power drawn in the last minute before it.

![Blue screen investigation with a main suspect and steps](docs/screenshots/crashes-en.png)

### Explains stutters in games
Not just "there was a spike", but why: the game was loading data, another program got in the way, video memory ran out, a clock dropped. And what limited the frame rate: the graphics card, the processor or, say, an AI model that occupied the graphics card. A cause counts only if it is clearly more common during stutters than in the rest of the recording.

![Causes of stutters in a recording](docs/screenshots/stutters-en.png)

### Names the culprit of a freeze
While you play, Volt catches stutters by itself and afterwards follows who waited for whom, for example: game → antivirus → `textures.pak`.

### Shows whether a change helped
Record a game before and after a new cooler, driver or setting. Volt compares FPS, 1 % lows, stutters, temperatures and clocks, and warns when the two runs are not comparable.

![Comparison of two recordings](docs/screenshots/compare-en.png)

### Finds out where your disk space went
A real folder tree with nested tiles. The helper recognises AI models, Docker disks, page and hibernation files, and can move a folder to another drive with every file verified and a way back.

![Folder map](docs/screenshots/space-en.png)

### Brings back deleted files
Searches NTFS, exFAT and FAT32, also after quick formatting and on drives Windows no longer opens (RAW), finds lost partitions, judges every file and shows pictures and text before saving. The drive is only read. On SSDs deleted files are usually erased at once, and Volt says so beforehand instead of promising miracles.

![Recovery of deleted files](docs/screenshots/recovery-en.png)

### Checks stability with a clear verdict
One button loads the processor, memory and graphics card and verifies every result. You get "no errors found" or the reason, plus the next step. For undervolting there is a check of the cores one by one that names the ones making errors.

![Stability checks](docs/screenshots/stress-en.png)

**Also inside:** finding the driver behind crackling sound, drive speed with the same tests as CrystalDiskMark, a RAM test, 160+ sensors, an FPS overlay, a PC health check, benchmarks, drive self-tests, driver updates, AMD graphics tuning, reversible Windows settings and `volt-cli` with a Prometheus exporter. → [All features](docs/FEATURES.md)

## Get started

1. Download `Volt-<version>-win-x64.zip` from [Releases](../../releases).
2. Unzip it anywhere and run `Volt.exe`. There is no installer, and .NET is not required. From then on Volt updates itself with one click.
3. Just looking? *Settings → Load demo recordings* adds two sample recordings.

**Windows may warn about an unknown publisher:** releases are not code-signed yet. Every release is built by [public GitHub Actions](../../actions) from this source and comes with a SHA-256 checksum.

**Administrator rights are optional.** Volt asks for them at the first start, because some sensors, drive details and system settings need them. If you decline, everything else works. CPU temperature and voltages also need the separate [PawnIO](https://pawnio.eu) driver.

## Can I trust it?

- **It changes nothing on its own.** Settings, drivers and graphics tuning are applied only after you choose and confirm them. Windows settings can be undone from a journal.
- **You can check where it comes from.** GitHub signs every package: `gh attestation verify Volt-<version>-win-x64.zip --repo Tort1k558/volt` proves that it was built from this code. Download Volt only from the releases page.
- **It stays offline.** Volt uses the network only when you ask or have agreed to it: update check, driver search, community results, a ping host you set, or measuring your connection with "Internet lags". It never reads serial numbers, and cuts your name and the name of the PC out of reports.
- **It does not guess.** A missing value is shown as "no access" or "not supported", never as zero. The [diagnostic rules](docs/DIAGNOSTICS.md) and [benchmark method](docs/BENCHMARKS.md) are public.
- **It is an alpha.** So far it has been tested mostly on one PC (Ryzen 5 3600, Radeon RX 6700 XT). Intel and NVIDIA reports are especially welcome.

## Help the project

- ⭐ **Star the repository** so that others can find it.
- 🖥 **Send a [hardware report](../../issues/new?template=hardware_report.yml)** from your PC: this is what helps most right now.
- 🐞 **[Report a bug](../../issues/new?template=bug_report.yml)** or suggest an idea in [Discussions](../../discussions).
- 🛠 **Contribute code:** [building from source](docs/BUILDING.md), [contributing guide](CONTRIBUTING.md).

## Roadmap

- **Later** — CPU power limits (PPT/TDC/EDC), AGESA version, SSD endurance (TBW), Vulkan/D3D12 GPU tests.
- **1.0** — signed releases and a compatibility list built from user reports.

## License

[Mozilla Public License 2.0](LICENSE). Third-party components: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md). Volt is not affiliated with any hardware vendor or with other diagnostic tools.
