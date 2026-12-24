# All features

**Monitoring**

| | |
|---|---|
| **Home** | "What happened?" leads from a problem in plain words to the answer; dashboard of CPU, GPU, memory and disks; one button to record; live charts; *Save last 5/30 min* from the rolling background recording. |
| **Sensors** | Every metric with current/min/avg/max, unit, source, state; search, favourites, synchronised charts. |
| **Games** | Recordings with events, checks and zoomable charts in tabs; the **Summary** begins with the answer: average FPS, 1 % / 0.1 % low, frame-time chart and stutters; export HTML / JSON / CSV. |
| **History by game** | History per game: average FPS, 1 % / 0.1 % low, stutters, trend, compare with the previous run; **per-game rules** for recording and the overlay. Notices by itself when a game has become lastingly better or worse, and shows what changed on the PC and in the measurements at that time. |
| **Stutter causes** | For every stutter: graphics card (also because of a heavy frame before it), video memory, clock drop, loading, paging, another program (named), full processor, the game itself or waiting. Uses the processor and graphics time of each frame plus activity sampled five times a second; compares with calm moments of the same recording; notices stutters on a timer. The name of the busiest other program is stored in the local database only and is not exported. |
| **Would an upgrade help?** | The frame rate a faster graphics card or processor could reach in a recorded game before the other part becomes the limit. No estimate when V-Sync or a frame cap decides, also one inside the game. |
| **What limited the frame rate** | Graphics card, processor, one thread of the game, memory, or none of them. It goes by the frames of the game itself, so the load of other programs is not put down to it; programs that used the graphics card at the same time are named with their load and video memory. A program that holds much video memory is mentioned as soon as the game starts. |
| **Compare** | Two intervals of the same metrics, with warnings when runs are not comparable — including **changed, added or removed drivers**. |
| **Overlay** | Ctrl+Alt+O: click-through over borderless and windowed games. Choose every value (FPS, 1 % low, frame time, latency, clocks, temperatures, power, fan, memory, time, any sensor), the order, one line or several, size, background and warning colours, with a live preview. |
| **Panel** | Large tiles for a second monitor or a screen in the case; double-click for full screen. |
| **Tray** | CPU temperature in the notification area, alerts for high temperatures, WHEA errors, driver resets, disk warnings and running out of memory or room on the system drive, plus **your own alerts on any sensor**; optional start with Windows (also elevated, without a UAC prompt). |

**Tests**

| | |
|---|---|
| **Speed** | CPU (integer, floating point, SIMD), applications (zlib, AES-256-GCM, SHA-256, sorting, ray tracing), memory, L1/L2/L3, **GPU** (FP32, VRAM bandwidth, PCIe transfers via Direct3D 11 compute). Median of five runs, history, Volt Score, **community comparison**. |
| **File recovery** | Deleted files on NTFS, exFAT and FAT: recycle bin, existing shadow copies, records of the file system (names, folders, fragmented and compressed files, emptied recycle bin) and search by content. After quick formatting it finds the earlier file tables with their names; RAW drives are opened by their spare header or read as a whole. It gets around a damaged NTFS file table: uses the spare copy, says how many records are lost, looks for their files by content and gives names back where that is certain. On NTFS it shows when a file was deleted and can begin the list with the latest. Raw photos of cameras are found by content too (Canon, Nikon, Sony, Fujifilm, Olympus, Panasonic, Pentax, Samsung, DNG), films of dash cameras and camcorders (TS, MTS), old Office documents, Outlook messages, RAR, PSD and music. On FAT32 it compares both copies of the table; on FAT32 and exFAT it also brings back existing files Windows can no longer open. It spares a dying drive: damaged places are not read again, and it can copy the drive first, going on after a break. Judges every file, previews pictures and text, only reads the searched drive. On SSDs deleted files are usually gone. Administrator rights. |
| **Drive speed** | The four tests of CrystalDiskMark's standard profile (SEQ1M Q8T1 and Q1T1, RND4K Q32T1 and Q1T1), reading and writing, as MB/s, IOPS or response time; verdict for the kind of drive, comparison with the previous measurement. Notices when other programs used the drive during the test and does not blame the drive then. |
| **Crackling and hitches** | Measures how long every driver keeps the processor (DPC/ISR, the method of LatencyMon) and names the one that does it again and again, with advice for its kind. Administrator rights. |
| **Memory latency** | In Speed: latency curve from L1 to RAM and between cores. |
| **Stability** | CPU (including AVX2/FMA) + RAM stress test that verifies every result and names the faulty core; **cores one by one** for undervolting and Curve Optimizer; says after a crash what was being tested; **GPU compute + video memory test** that compares every pass bit for bit; **everything at once** with a recording to check the power supply and cooling. Six ready-made checks with one start button and a verdict with the next step. Time and temperature limits, stop on first error. |

**System**

| | |
|---|---|
| **Memory test** | Answers "Is the memory sound?": 6 algorithms on all cores, remaining time, the rated speed of every module, and steps when errors were found. |
| **Graphics card** | AMD tuning through the driver's own ADLX: power limit, clock, voltage, video memory clock, reset to factory. |
| **Black box** | Keeps thread switches, wake-ups, drive operations and frames of the last seconds in memory. It catches stutters by itself while a game is recorded and follows who waited for whom after the game: the program, file or lack of processor time behind it becomes part of the recording. For ordinary programs it is optional; Ctrl+Alt+F examines the last seconds of any program. Administrator rights. |
| **Automatic undervolt** (experimental, hidden) | AMD Radeon: lowers the voltage in 15 mV steps, checks every step under steady and bursty load with bit-exact results, stops at the first failure, steps back 30 mV and verifies for five minutes. "Cooler and quieter" then lowers the power limit while the speed stays within 1 %; "Faster" keeps the power limit. Shows power, temperatures, fan and speed before and after. On any problem, on cancelling and after a freeze the card returns to factory settings. |
| **Disk space** | **Helper** for a full system drive: recognises AI models, Docker and WSL disks, the page and hibernation files, Steam and developer caches, and offers a fitting action (verified move to another drive with a link and a way back, compacting, turning off). **Folder map**: a real tree with nested tiles, largest files, long untouched folders. |
| **Blue screen investigation** | Suspects with evidence from stop codes, their documented parameters and the PC's configuration, an ordered plan, and whether a change helped. |
| **Health check** | Memory below its rated speed (XMP/EXPO off), single channel or modules in one channel, mixed kits; GPU PCIe link and **Resizable BAR (SAM)**, HAGS, Game Mode; monitor refresh rate; power plan; **state of the drives**, free space, page file; Windows start time; pending restart; device problems, old GPU driver, temperatures. One-file HTML PC report. |
| **System** | **Change history** (BIOS, memory, GPU driver, disks, Windows, drivers and installed updates over time) and inventory in tabs: CPU with caches and instructions, board/BIOS, RAM modules, GPUs, disks, Windows, security, battery wear, devices, hardware events. |
| **Disks** | Start the drive's own short/extended self-test and read the result; NVMe health log (wear, TB written, media errors, unsafe shutdowns), SATA SMART table with thresholds, Windows reliability counters. |
| **Drivers** | **Driver updates** from the Microsoft catalog (search, install the selected ones after a restore point; a policy block of Windows Update is lifted only for the operation); link to the graphics vendor drivers; All drivers with provider, version, date and signature; devices with problem codes. |
| **Crashes** | Blue screens from the Windows log and minidumps with the **probable driver**; **sudden stops without a blue screen** by kind: power button, while shutting down, restarted at once, without a trace; series of failures; **the last minute before a crash** — temperatures, load, memory and power drawn from the background recording; crashes of programs and games by faulting module. Shows when Windows ran out of memory and which games took it. |
| **Windows settings** | Reversible settings in groups (games, power, interface, privacy, a short list of services that are safe to switch off) and a separate "Security — at your own risk" group that is never recommended or preselected. Startup programs with the time each one cost, measured by Windows. Page file, restore point, component cleanup. Nothing changes without confirmation; every change is journalled and can be undone. |
| **Cleanup** | Temporary files, error reports, thumbnail, browser and shader caches, old update downloads, Recycle Bin — **analysed and shown before deletion**. Spares freshly unpacked files and folders of running programs; never the registry, Prefetch, cookies, passwords or history. |

**Automation**: rolling background recording that survives crashes as "Before the crash", almost to the last second, automatic recording when a game starts: from Steam/Epic/GOG/Xbox/EA/Ubisoft/Battle.net/Riot, or from any folder when Windows knows it, and `volt-cli` (record to CSV/JSON, Prometheus exporter, benchmarks, stress, drive speed, file recovery, DPC, SMART, minidumps).

Search everything with Ctrl+K, one-click PC report (HTML) for forums and support. Russian and English, light and dark theme, grouped navigation, keyboard friendly, 100–200 % scaling.

[← Back to README](../README.md)
