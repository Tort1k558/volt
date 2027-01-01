# Contributing to Volt

Thank you for helping. Issues and pull requests are welcome in English or Russian.

## The most useful contribution: a hardware report

Volt has been tested mostly on one PC with an AMD processor and graphics card. Intel, NVIDIA and laptops are what we know least about.

1. In Volt open *My PC*, press *Copy in short*, and save the *PC report…*.
2. Open a [hardware report](../../issues/new?template=hardware_report.yml), paste the text, drag the file in and write what is wrong or
   missing. "Everything is right" is a useful report, too.

The PC report has no serial numbers; your name and the name of the PC are cut out. Names of other people, for example in the name of
headphones, cannot be recognised: open it and have a look before you post it.

### Every sensor, for those who like the terminal

Volt only claims support for sensors that someone has actually checked. To add your PC to
[docs/SENSOR_COVERAGE.md](docs/SENSOR_COVERAGE.md):

1. Download `volt-cli-<version>-win-x64.zip` from [Releases](../../releases), unzip it and run
   `volt-cli.exe 15 report-user.md` in a terminal in that folder.
2. If you have PawnIO installed, run it again from an elevated terminal: `volt-cli.exe 15 report-admin.md`.
3. Attach both files to the hardware report.

The report contains model names, driver versions and sensor values only — no serial numbers, addresses or
account names. Please check it before posting anyway.

## Development

```powershell
dotnet restore --locked-mode
dotnet build -c Release
dotnet test -c Release
dotnet run --project src/Volt.Desktop
```

* .NET 10 SDK, Windows 10/11 x64. Visual Studio 2022+ or Rider work; so does plain `dotnet`.
* Dependencies are pinned centrally in `Directory.Packages.props`; lock files are committed. After changing a
  package version run `dotnet restore --force-evaluate` and commit the updated `packages.lock.json`.
* `Volt.Core` must not depend on WPF or on hardware. Put Windows specifics into `Volt.Windows`.
* UI strings live in `src/Volt.Core/Localization/*.{en,ru}.json`. Every key must exist in both languages with
  the same `{0}` placeholders — a test enforces it.
* Run the app with `--demo` to load demo sessions, `--lang=en|ru` to force a language, `--page=<name>` to open a
  page (overview, system, drivers, sensors, sessions, compare, benchmark, stress, settings).

## Rules for diagnostics

A new rule needs: an id and a version, the metrics it requires, a precise condition and minimum duration,
a message, a next step, and a sentence about what it does **not** prove. Add tests for a positive, a negative,
a boundary and an incomplete data set (see `tests/Volt.Tests/RuleTests.cs`). A required metric that is
missing must produce *Not checked*, never *OK*. Changing a rule's behaviour means bumping its version.

## Rules for benchmarks

Changing a kernel, a buffer size or the timing changes results: bump `BenchRunner.MethodVersion`, re-measure
the reference machine and update `docs/BENCHMARKS.md`. Never tune numbers to match another tool.

## What we will not merge

Overclocking or voltage control, fan control, "PC cleaners" and registry tweaks, automatic driver
installation, telemetry, accounts or cloud services, and verdicts that software sensors cannot support
(for example "your PSU is failing").

## Pull requests

* Keep a PR focused; describe what you checked and on which hardware.
* `dotnet build` must be warning-free and `dotnet test` green.
* By contributing you agree that your contribution is licensed under MPL-2.0.
