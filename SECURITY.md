# Security policy

## Reporting a vulnerability

Please do not describe it in a public issue. Use *Security → Report a vulnerability* in this repository. If you do not see that
button, open an issue that says only that you have found a vulnerability, without any details, and you will be told how to send them.
You can expect an answer within a week. English and Russian are both fine.

Supported versions: the latest release only.

## What Volt touches

- **Rights.** Volt runs with administrator rights only if you have agreed. It then reads sensors, drives and the logs of Windows, and
  changes Windows settings, drivers or AMD graphics tuning only after you have confirmed it.
- **Kernel drivers.** Volt ships none and installs none for itself. If you have installed [PawnIO](https://pawnio.eu), it reads sensors through
  it (LibreHardwareMonitorLib).
- **Network.** Only when you ask or have agreed: updates, driver search, community results, a ping host you have set, and the check of your
  connection. There is no telemetry.
- **Updates.** Volt downloads a release only from this repository over HTTPS, compares its SHA-256 with the file beside it, and tries it out
  before it replaces itself. The checksum protects against damaged downloads, not against a stolen account: both files come from the
  same page. The releases are not code-signed yet. GitHub attests where each package was built:
  `gh attestation verify Volt-<version>-win-x64.zip --repo Tort1k558/volt`.
- **Other programs.** Frames are measured with Intel PresentMon, which comes with Volt and is checked against a fixed SHA-256 when it is built.
