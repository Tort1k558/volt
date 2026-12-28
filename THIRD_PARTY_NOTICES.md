# Third-party notices

Volt is licensed under the Mozilla Public License 2.0 (see `LICENSE`). The release package includes the
following third-party components. Versions are pinned in `Directory.Packages.props` and `packages.lock.json`.

| Component | Version | Licence | Source |
|---|---|---|---|
| LibreHardwareMonitorLib | 0.9.6 | MPL-2.0 | https://github.com/LibreHardwareMonitor/LibreHardwareMonitor |
| DiskInfoToolkit | 1.1.2 | MPL-2.0 | https://github.com/Blacktempel/DiskInfoToolkit |
| RAMSPDToolkit-NDD | 1.4.2 | MPL-2.0 | https://github.com/Blacktempel/RAMSPDToolkit |
| BlackSharp.Core | 1.0.7 | MPL-2.0 | https://github.com/Blacktempel/BlackSharp |
| HidSharp | 2.6.4 | Apache-2.0 | https://software.seekye.com/hidsharp |
| Microsoft.Data.Sqlite (+ .Core) | 10.0.16 | MIT | https://github.com/dotnet/efcore |
| SQLitePCLRaw (bundle_e_sqlite3, core, provider, lib) | 2.1.14 | Apache-2.0 | https://github.com/ericsink/SQLitePCL.raw |
| SQLite | bundled by SQLitePCLRaw | Public domain | https://sqlite.org/copyright.html |
| System.Management, System.Diagnostics.EventLog, System.IO.Ports, System.IO.FileSystem.AccessControl | 10.0.x / 5.0.0 | MIT | https://github.com/dotnet/runtime |
| Mono.Posix.NETStandard | 1.0.0 | MIT | https://github.com/mono/mono |
| Vortice.Direct3D11, Vortice.Direct3D12, Vortice.DXGI, Vortice.D3DCompiler, Vortice.DirectX, Vortice.Mathematics | 3.9.0 | MIT | https://github.com/amerkoleci/Vortice.Windows |
| SharpGen.Runtime (+ COM) | 2.4.2-beta | MIT | https://github.com/SharpGenTools/SharpGenTools |
| Microsoft.Diagnostics.Tracing.TraceEvent | 4.0.2 | MIT | https://github.com/microsoft/perfview |
| Intel PresentMon (console, `presentmon\PresentMon.exe`, run as a separate process) | 2.6.1 | MIT (`presentmon\LICENSE.txt`) | https://github.com/GameTechDev/PresentMon |
| .NET runtime, WPF and Windows Forms (self-contained release) | 10.0 | MIT | https://github.com/dotnet/runtime, https://github.com/dotnet/wpf, https://github.com/dotnet/winforms |

Development-only dependencies (not shipped): xunit (Apache-2.0), xunit.runner.visualstudio (Apache-2.0),
Microsoft.NET.Test.Sdk (MIT).

## Kernel driver

Volt does **not** include, install or load a kernel driver of its own. LibreHardwareMonitorLib can use the
PawnIO driver (https://pawnio.eu, © namazso) when the user has installed it separately and Volt runs as
administrator. PawnIO modules embedded in LibreHardwareMonitorLib are distributed under that library's licence.
Redistribution of the PawnIO driver itself is not part of Volt.

## MPL-2.0 source availability

The source code of the MPL-2.0 components is available at the links above. Volt does not modify them.

The full texts of the MIT and Apache-2.0 licences are available at https://opensource.org/license/mit and
https://www.apache.org/licenses/LICENSE-2.0.


## Reference tables (Catalog folder)

- `Catalog/cpu.jsonl` — selected fields from [cpu-spec-dataset](https://github.com/felixsteinke/cpu-spec-dataset) by Felix Steinke and contributors, AGPL-3.0 (`Catalog/felixsteinke-LICENSE.txt`). Separate data file, optional: removing it does not affect live detection.
- `Catalog/gpu.jsonl` — selected fields from [RightNow GPU Database](https://github.com/RightNow-AI/RightNow-GPU-Database) by RightNow AI and contributors, Apache-2.0 (`Catalog/RightNow-AI-LICENSE.txt`).

See `Catalog/NOTICE.md` for revisions and how to rebuild them with `tools/dev/build_catalog.py`.

## Notepad State Library (sample files in the tests, description of the format)

https://github.com/ogmini/Notepad-State-Library

Two of its sample files are part of the tests. Volt reads the tabs of Notepad with code of its own, written after the description there.

```text
MIT License

Copyright (c) 2025 ogmini

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```
