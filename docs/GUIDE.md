# Volt: task guide

Short step-by-step scenarios for common questions. Volt changes nothing on the PC without your confirmation; all
recordings and results stay on this computer.

> Tip: for all sensors (CPU temperature and power, fans) run Volt as administrator — the button on Home, or
> Settings → Start with Windows → with all sensors.

## 1. A game stutters or runs slower than before

1. Turn on Settings → "Record games automatically" (or press **Ctrl+R** before starting the game).
2. Play for 10–15 minutes as usual. Press **Ctrl+Alt+M** when a hitch happens — the recording gets a marker.
3. Open **Games** → the recording (games are recorded automatically):
   - Events: stutters, temperature, CPU held below maximum, GPU power limit, WHEA errors;
   - Frames: average FPS, 1 % / 0.1 % low, frame-time chart;
   - Charts: click an event and the charts show its interval.
4. The **Games** page shows whether the game runs better or worse than in earlier recordings.

What to look for: hitches together with rising temperature → cooling; with "CPU below maximum" → power limits; with
disk activity or high memory commit → background work, page file, too little RAM.

## 2. Did a change help (new cooler, driver, setting)?

1. Record a session **before** the change (a game or a stress test, same length).
2. Make the change and record **after** under the same conditions.
3. **Compare**: choose A and B. Volt shows the difference of every metric and of frames ("B better / worse"; changes
   under 3 % are treated as noise) and warns when conditions differ (power plan, driver, display mode).
4. "Save HTML…" gives one file for a forum.

## 3. The PC shuts down, restarts or freezes

1. **Blue screens**: stop code, probable driver and a hint for every crash.
2. **Tools → Check stability → Full check** (15 minutes): CPU, memory and GPU together with a recording. A wrong result
   means instability (overclock, XMP, voltage); a shutdown under load points to the power supply or overheating.
3. If the PC turned off during the test, the background recording keeps the minutes before it — see Games.

## 4. General check after building or buying a PC

1. **Home → All checks**: memory speed (XMP) and channels, GPU PCIe mode, Resizable BAR, monitor refresh rate, power plan,
   disk space, page file, problem devices.
2. **Disks**: health, wear, errors; "Short test" runs the drive's own self-test (administrator).
3. **Benchmark**: save the result — the History tab shows if the PC gets slower over time.
4. **Latency**: memory and cache latency, driver latency (DPC) — matters for audio and games.

## 5. Free space and speed up Windows start

1. **Cleanup**: the analysis shows how much each category frees; only what you select is deleted.
2. **Optimization**: every setting has a description and a risk label, and every change can be undone. The Startup tab
   switches programs off the same way Task Manager does.
3. The "What Volt does not do" tab explains why there is no registry cleaning and no disabling of protection.

## 6. Ask for help on a forum

- **PC report…** (Home → All checks and My PC) — one HTML file with configuration, checks, disks, blue screens and recent
  recordings. No serial numbers, user or computer names.
- Recording report: Games → "…" → HTML; a chart: right-click → "Save as PNG…".

## Keyboard shortcuts

| Keys | Action |
|---|---|
| Ctrl+K / Ctrl+F | Search pages, sensors, settings and actions |
| Ctrl+1 … Ctrl+6 | Go to a section of the side bar |
| Alt+← | Back to the start page of the section |
| Ctrl+Alt+F | Explain why a program just froze |
| Ctrl+R | Start / stop recording |
| Ctrl+M, Ctrl+Alt+M | Marker in the recording (the second works from any program, even a game) |
| Ctrl+Alt+O | Overlay over the game |
| F1 | Shortcut list |

## What Volt does not prove

Every event and check in Volt comes with a "what this does not prove" note. A coincidence in time is a hint, not a
cause; a sensor value is what the device reports, not a reference measurement. When data is missing, Volt says
"not checked", not "all fine".
