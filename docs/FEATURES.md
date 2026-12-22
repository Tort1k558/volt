# All features

**Monitoring**

| | |
|---|---|
| **Home** | "What happened?" leads from a problem in plain words to the answer; dashboard of CPU, GPU, memory and disks; one button to record; live charts; *Save last 5/30 min* from the rolling background recording. |
| **Sensors** | Every metric with current/min/avg/max, unit, source, state; search, favourites, synchronised charts. |
| **Games** | Recordings with events, checks and zoomable charts in tabs; the **Summary** begins with the answer: average FPS, 1 % / 0.1 % low, frame-time chart and stutters; export HTML / JSON / CSV. |
| **History by game** | History per game: average FPS, 1 % / 0.1 % low, stutters, trend, compare with the previous run; **per-game rules** for recording and the overlay. |
| **Stutter causes** | For every stutter: graphics card, video memory, clock drop, loading, paging, another program (named), full processor, the game itself or waiting. Uses the processor and graphics time of each frame plus activity sampled five times a second; compares with calm moments of the same recording; notices stutters on a timer. The name of the busiest other program is stored in the local database only and is not exported. |
| **Would an upgrade help?** | The frame rate a faster graphics card or processor could reach in a recorded game before the other part becomes the limit. No estimate when a frame cap decides. |
| **Compare** | Two intervals of the same metrics, with warnings when runs are not comparable — including **changed, added or removed drivers**. |
| **Overlay** | Ctrl+Alt+O: click-through over borderless and windowed games. Choose every value (FPS, 1 % low, frame time, latency, clocks, temperatures, power, fan, memory, time, any sensor), the order, one line or several, size, background and warning colours, with a live preview. |
| **Panel** | Large tiles for a second monitor or a screen in the case; double-click for full screen. |
| **Tray** | CPU temperature in the notification area, alerts for high temperatures, WHEA errors, driver resets and disk warnings, plus **your own alerts on any sensor**; optional start with Windows (also elevated, without a UAC prompt). |

**Tests**

| | |
|---|---|
| **Benchmark** | CPU (integer, floating point, SIMD), applications (zlib, AES-256-GCM, SHA-256, sorting, ray tracing), memory, L1/L2/L3, **GPU** (FP32, VRAM bandwidth, PCIe transfers via Direct3D 11 compute), disks. Median of five runs, history, Volt Score, **community comparison**. |
| **File recovery** | Deleted files on NTFS, exFAT and FAT: recycle bin, existing shadow copies, records of the file system (names, folders, fragmented and compressed files, emptied recycle bin) and search by content. Judges every file, previews pictures and text, only reads the searched drive. On SSDs deleted files are usually gone. Administrator rights. |
| **Drive speed** | The four tests of CrystalDiskMark's standard profile (SEQ1M Q8T1 and Q1T1, RND4K Q32T1 and Q1T1), reading and writing, as MB/s, IOPS or response time; verdict for the kind of drive, comparison with the previous measurement, warning when repeats differ a lot. |
| **Crackling and hitches** | Measures how long every driver keeps the processor (DPC/ISR, the method of LatencyMon) and names the one that does it again and again, with advice for its kind. Administrator rights. |
| **Memory latency** | In Speed: latency curve from L1 to RAM and between cores. |
| **Stability** | CPU + RAM stress test that verifies every result; **GPU compute + video memory test** that compares every pass bit for bit; **everything at once** with a recording to check the power supply and cooling. Six ready-made checks with one start button and a verdict with the next step. Time and temperature limits, stop on first error. |

**System**

| | |
|---|---|
| **Memory and overclocking** | **MemTest-style RAM test** inside Windows (6 algorithms, all cores, flipped-bit statistics) with the rated speed of every module; **AMD graphics card tuning** through the driver's own ADLX: power limit, clock, voltage, video memory clock, reset to factory. |
| **Black box** | Keeps thread switches, wake-ups, drive operations and frames of the last seconds in memory. It catches stutters by itself while a game is recorded and follows who waited for whom after the game: the program, file or lack of processor time behind it becomes part of the recording. For ordinary programs it is optional; Ctrl+Alt+F examines the last seconds of any program. Administrator rights. |
| **Automatic undervolt** (experimental, hidden) | AMD Radeon: lowers the voltage in 15 mV steps, checks every step under steady and bursty load with bit-exact results, stops at the first failure, steps back 30 mV and verifies for five minutes. "Cooler and quieter" then lowers the power limit while the speed stays within 1 %; "Faster" keeps the power limit. Shows power, temperatures, fan and speed before and after. On any problem, on cancelling and after a freeze the card returns to factory settings. |
| **Disk space** | **Helper** for a full system drive: recognises AI models, Docker and WSL disks, the page and hibernation files, Steam and developer caches, and offers a fitting action (verified move to another drive with a link and a way back, compacting, turning off). **Folder map**: a real tree with nested tiles, largest files, long untouched folders. |
| **Blue screen investigation** | Suspects with evidence from stop codes, their documented parameters and the PC's configuration, an ordered plan, and whether a change helped. |
| **Health check** | Memory below its rated speed (XMP/EXPO off), single channel or modules in one channel, mixed kits; GPU PCIe link and **Resizable BAR (SAM)**, HAGS, Game Mode; monitor refresh rate; power plan; **Windows start time and the programs that slow it**; pending restart; free space, page file; device problems, old GPU driver, temperatures. Masonry cards, one-file HTML PC report. |
| **System** | **Change history** (BIOS, memory, GPU driver, disks, Windows, drivers and installed updates over time) and inventory in tabs: CPU with caches and instructions, board/BIOS, RAM modules, GPUs, disks, Windows, security, battery wear, devices, hardware events. |
| **Disks** | Start the drive's own short/extended self-test and read the result; NVMe health log (wear, TB written, media errors, unsafe shutdowns), SATA SMART table with thresholds, Windows reliability counters. |
| **Drivers** | **Driver updates** from the Microsoft catalog (search, install the selected ones after a restore point; a policy block of Windows Update is lifted only for the operation); link to the graphics vendor drivers; All drivers with provider, version, date and signature; devices with problem codes. |
| **Blue screens** | Stop codes from the Windows log and minidumps with the **probable driver** (faulting address / crashing stack), the most frequent codes and an honest hint; **program and game crashes** by faulting module with a hint when the graphics driver is at fault. |
| **Optimization** | **"Security — at your own risk"** group (turn off Defender, Memory integrity, VBS, SmartScreen, UAC prompt, pause updates — all reversible); Reversible Windows settings in groups (games: Game Bar recording, Game Mode, windowed-game optimisations, HAGS, mouse acceleration; power plan, hibernation, Fast Startup; interface; privacy), a short list of services that are safe to switch off, startup programs (the same switch as Task Manager), page file with a recommendation from your recorded peak commit, restore point, TRIM, component cleanup. Every change is journaled and can be undone; a *About* tab lists the myths it refuses (registry cleaning, disabling the page file, "RAM cleaners", network "accelerators"). |
| **Cleanup** | Temporary files, error reports, thumbnail, browser and shader caches, old update downloads, Recycle Bin — **analysed and shown before deletion**; never the registry, Prefetch, cookies, passwords or history. |

**Automation**: rolling background recording that survives crashes as a "Before the crash" session, automatic recording when a game from Steam/Epic/GOG/Xbox/EA/Ubisoft/Battle.net/Riot starts, and `volt-cli` (record to CSV/JSON, Prometheus exporter, benchmarks, stress, latency, DPC, SMART, minidumps).

Search everything with Ctrl+K, one-click PC report (HTML) for forums and support. Russian and English, light and dark theme, grouped navigation, keyboard friendly, 100–200 % scaling.





[← Back to README](../README.md)
