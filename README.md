<p align="center"><img src="docs/logo.png" width="104" alt="Volt logo"></p>

<h1 align="center">Volt</h1>

<p align="center">
  <b>Find out why your PC runs slow, overheats or crashes — and whether your fix helped.</b><br>
  Free, open-source hardware diagnostics for Windows 11. No ads, no account, no telemetry.
</p>

<p align="center">
  <a href="../../releases"><b>⬇ Download</b></a> &nbsp;·&nbsp;
  <a href="https://tort1k558.github.io/volt/">Website</a> &nbsp;·&nbsp;
  <a href="docs/GUIDE.md">How do I…?</a> &nbsp;·&nbsp;
  <a href="docs/FEATURES.md">All features</a> &nbsp;·&nbsp;
  <a href="docs/CHANGES-ON-YOUR-PC.md">What it changes on your PC</a> &nbsp;·&nbsp;
  <a href="README.ru.md">Русский</a>
</p>

<p align="center">
  <a href="../../actions/workflows/ci.yml"><img alt="CI" src="../../actions/workflows/ci.yml/badge.svg"></a>
  <a href="../../releases"><img alt="Release" src="https://img.shields.io/github/v/release/Tort1k558/volt?include_prereleases&label=release&color=8b5cf6"></a>
  <img alt="Windows 11 x64" src="https://img.shields.io/badge/Windows%2011-x64-0b5cc4">
  <img alt="License: MPL-2.0" src="https://img.shields.io/badge/license-MPL--2.0-1e8a47">
</p>

![Volt overview: processor, graphics, memory and drives](docs/screenshots/overview-en.png)

## What it is for

Most hardware tools show dozens of numbers and leave the conclusions to you. **Volt answers the question "what happened?"**: it records what went on, points at the likely cause, says what to do next — and tells you plainly what it cannot prove.

| What happened | What Volt does |
|---|---|
| [A game stutters](https://tort1k558.github.io/volt/game-stutters/) | Records it and names the cause: video memory, another program, loading, clocks |
| [Blue screen, PC goes off](https://tort1k558.github.io/volt/blue-screen/) | Names the main suspect and gives you a plan, step by step |
| [Files are gone](https://tort1k558.github.io/volt/recover-deleted-files/) | Finds what was deleted and shows what is intact before you save it |
| [Disk is full](https://tort1k558.github.io/volt/disk-full/) | Shows what took the space and helps to clean up or move it |
| [Hot or noisy](https://tort1k558.github.io/volt/overheating/) | Tells whether the temperatures are normal |
| [The PC is slow](https://tort1k558.github.io/volt/slow-pc/) | Names the cause: a program, the memory, the drive or a driver |
| [No sound, crackling](https://tort1k558.github.io/volt/no-sound/) | Finds where the sound gets lost and which driver gets in the way |
| [A suspicious USB stick](https://tort1k558.github.io/volt/fake-usb-stick/) | Checks whether its size is real |

The links lead to short guides that also help without Volt.

**It also answers:** [whether a drive is dying](https://tort1k558.github.io/volt/is-my-drive-dying/), why [copying is slow](https://tort1k558.github.io/volt/copying-is-slow/), why the [PC turns off in games](https://tort1k558.github.io/volt/pc-turns-off-while-gaming/), why a [program does not start because a DLL is missing](https://tort1k558.github.io/volt/blue-screen/#dll), why the internet lags or [pages do not open](https://tort1k558.github.io/volt/pages-do-not-open/), why [nobody hears you](https://tort1k558.github.io/volt/microphone-not-working/), why a [Windows update keeps failing](https://tort1k558.github.io/volt/windows-update-fails/), why the PC starts slowly, [does not sleep or wakes by itself](https://tort1k558.github.io/volt/pc-does-not-sleep/), [what fills the memory when no program does](https://tort1k558.github.io/volt/memory-full-no-program/), [which driver an unknown device needs](https://tort1k558.github.io/volt/unknown-device-driver/), which program keeps a file or a stick busy, which USB device keeps disconnecting, and where the document is that you did not save. → [How do I…?](docs/GUIDE.md)

<table>
  <tr>
    <td width="50%"><a href="docs/screenshots/crashes-en.png"><img src="docs/screenshots/crashes-en.png" alt="Blue screens"></a><br><b>Blue screens</b><br>What the last crash was, what to do next, and whether you can go on using the PC.</td>
    <td width="50%"><a href="docs/screenshots/stutters-en.png"><img src="docs/screenshots/stutters-en.png" alt="Stutters in games"></a><br><b>Stutters in games</b><br>One sentence after the game: was it smooth, what got in the way, what to do.</td>
  </tr>
  <tr>
    <td width="50%"><a href="docs/screenshots/recovery-en.png"><img src="docs/screenshots/recovery-en.png" alt="Deleted files"></a><br><b>Deleted files</b><br>NTFS, exFAT, FAT32, after formatting and on RAW drives. The drive is only read.</td>
    <td width="50%"><a href="docs/screenshots/space-en.png"><img src="docs/screenshots/space-en.png" alt="Disk space"></a><br><b>Disk space</b><br>A folder tree, a helper, and moving with every file verified.</td>
  </tr>
  <tr>
    <td width="50%"><a href="docs/screenshots/compare-en.png"><img src="docs/screenshots/compare-en.png" alt="Before and after"></a><br><b>Before and after</b><br>Did the new cooler, driver or setting help?</td>
    <td width="50%"><a href="docs/screenshots/stress-en.png"><img src="docs/screenshots/stress-en.png" alt="Stability"></a><br><b>Stability</b><br>Load with verified results and a clear verdict.</td>
  </tr>
</table>

**Also inside:** a memory test, an FPS overlay, sensors, drive speed with the same tests as CrystalDiskMark, drive self-tests, driver updates, AMD graphics tuning, reversible Windows settings, `volt-cli`. → [All features](docs/FEATURES.md)

## Get started

1. Download `Volt-<version>-win-x64.zip` from [Releases](../../releases).
2. Unzip it anywhere and run `Volt.exe`. There is no installer, and .NET is not required. From then on Volt updates itself with one click.
3. Just looking? *Games → Load demo recordings* adds two sample recordings.

**Windows may warn about an unknown publisher:** releases are not code-signed yet. Every release is built by [public GitHub Actions](../../actions) from this source and comes with a SHA-256 checksum.

**Administrator rights are optional.** Volt asks once, on its first page, because some sensors, drive details and system settings need them. If you decline, everything else works. CPU temperature and voltages also need the separate [PawnIO](https://pawnio.eu) driver. On PCs with an ARM processor (Snapdragon) Volt runs as well, but without these values.

## Can I trust it?

- **It changes nothing on its own.** Settings, drivers and graphics tuning are applied only after you choose and confirm them. Windows settings can be undone from a journal.
- **You can check where it comes from.** GitHub signs every package: `gh attestation verify Volt-<version>-win-x64.zip --repo Tort1k558/volt` proves that it was built from this code. Download Volt only from the releases page.
- **It stays offline.** Volt uses the network only when you ask or have agreed to it: update check, driver search, community results, a ping host you set, or measuring your connection with "Internet trouble". It never reads serial numbers, and cuts your name and the name of the PC out of reports.
- **It does not guess.** A missing value is shown as "no access" or "not supported", never as zero. The [diagnostic rules](docs/DIAGNOSTICS.md) and [benchmark method](docs/BENCHMARKS.md) are public.
- **It is written with the help of AI.** The code is public, and automated tests run for every change. Judge it by what you can check.
- **It is a beta.** So far it has been tested mostly on one PC (Ryzen 5 3600, Radeon RX 6700 XT). Intel and NVIDIA reports are especially welcome.

## Help the project

- ⭐ **Star the repository** so that others can find it.
- 🖥 **Tell us [how Volt works on your PC](../../issues/new?template=hardware_report.yml)**, above all with Intel, NVIDIA or a laptop. It takes about three minutes and is what helps most right now.
- 🐞 **Something wrong?** In Volt: *Settings → Report a problem*, or [here](../../issues/new?template=bug_report.yml). One sentence is enough to begin with.
- 💬 **Questions and ideas** are welcome in [Discussions](../../discussions).
- 🛠 **Contribute code:** [building from source](docs/BUILDING.md), [contributing guide](CONTRIBUTING.md).

## Roadmap

- **Later** — CPU power limits (PPT/TDC/EDC), AGESA version, SSD endurance (TBW), Vulkan/D3D12 GPU tests.
- **1.0** — signed releases and a compatibility list built from user reports.

## License

[Mozilla Public License 2.0](LICENSE). Third-party components: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md). Volt is not affiliated with any hardware vendor or with other diagnostic tools.
