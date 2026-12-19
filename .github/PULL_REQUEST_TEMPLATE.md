## What changes

## How it was checked
- [ ] `dotnet build -c Release` has no warnings
- [ ] `dotnet test -c Release` passes
- [ ] Hardware it was tried on (if it touches sensors, benchmarks or the stress test):

## Checklist
- [ ] New UI strings exist in both `*.en.json` and `*.ru.json`
- [ ] New or changed rules have positive, negative, boundary and incomplete-data tests and a version bump
- [ ] Benchmark changes bump `BenchRunner.MethodVersion` and update `docs/BENCHMARKS.md`
- [ ] No personal identifiers are read or exported
