# Honest diagnostics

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

[← Back to README](../README.md)
