# Building from source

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

## Architecture

| Project | Responsibility |
|---|---|
| `Volt.Core` | Data model, sampler, live buffer, diagnostic rules, aggregation, comparison, localisation, trace replay. No WPF or hardware dependencies. |
| `Volt.Windows` | Windows API / PDH, LibreHardwareMonitor, Windows Storage, PresentMon and ping sources; inventory, drivers, event log, SMART/NVMe, PCIe link, health check, minidump analysis, DPC/ISR (ETW), cleanup. |
| `Volt.Storage` | SQLite with versioned migrations, batched recorder, crash recovery, HTML/JSON export and import. |
| `Volt.Bench` | CPU/memory/cache/disk/application benchmarks, latency probes, Volt Score, stability test. |
| `Volt.Gpu` | Direct3D 11 compute: GPU benchmarks and GPU/VRAM stability test (Vortice, MIT). |
| `Volt.Desktop` | WPF + MVVM UI, themes, charts, recording life cycle. |
| `tests/Volt.Tests` | Rules on positive/negative/boundary/incomplete data, storage, crash and full-disk handling, export safety, localisation parity, benchmark and stress logic. |

[← Back to README](../README.md)
