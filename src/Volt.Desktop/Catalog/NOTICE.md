# Offline data files

These independent reference tables are optional. Removing them does not disable live hardware detection.
Volt matches exact normalized model names, not an approximate score. Data may be incomplete or inaccurate;
reported speeds and live values take precedence. No device identifiers are sent online.

- cpu.jsonl: selected and normalized AMD and Intel fields from the [cpu-spec-dataset](https://github.com/felixsteinke/cpu-spec-dataset/tree/c1eb2bf35d30b6bd8ca6940623bf9756a4764776/dataset), Felix Steinke and contributors. Distributed under AGPL-3.0, see felixsteinke-LICENSE.txt. Source CSV files: amd-cpus.csv and intel-cpus.csv at that revision.
- gpu.jsonl: selected and normalized fields from [RightNow GPU Database](https://github.com/RightNow-AI/RightNow-GPU-Database/tree/e7a1bad16ef0261e1b53aaf67034b6a3d625d10e), RightNow AI and contributors. Apache-2.0, see RightNow-AI-LICENSE.txt. Source: data/all-gpus.json at that revision.

The field "limit" of cpu.jsonl is the highest temperature inside of the processor as its maker states it: "Max. Operating Temperature (Tjmax)" for AMD Ryzen, Threadripper and EPYC, "TJUNCTION" or "Max Operating Temperature" for Intel. Entries with several values are left out.

Changes by Volt: selected fields, stripped invalid characters, standardized keys and converted to editable UTF-8 JSON Lines. The data files themselves are the preferred form for editing. To reproduce them from upstream, place the three source files in a directory and run python tools/dev/build_catalog.py DIRECTORY from the repository root.
