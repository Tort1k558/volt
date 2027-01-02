# Benchmark method (method v1, score formula v1)

Volt's benchmark measures throughput and latency with simple, published kernels. It does not try to reproduce
or match AIDA64, Cinebench or any other tool, and its numbers should not be compared with theirs.

## Procedure

* Every test is prepared (buffers allocated and touched), run once to warm up (JIT, caches, boost clocks),
  then measured **5 times** (disk tests **3 times**). One measured run lasts about 1 s (disk 2 s).
* The result is the **median**; the table also shows min–max and the spread `±(max − min) / median / 2`.
* Multi-threaded tests use one dedicated thread per logical processor, started together behind a barrier;
  the result is the sum of per-thread rates. Latency tests run on one thread pinned to one logical processor.
* Units are decimal: GB/s = 10⁹ bytes/s, MB/s = 10⁶ bytes/s.
* The report records the .NET runtime, vector width, logical processors, method version and the configuration
  snapshot. Results of different method versions are **not comparable**.

## Tests

| Id | What runs | Unit |
|---|---|---|
| `cpu.int.1t`, `cpu.int.mt` | Four independent xorshift / 64-bit multiply / rotate chains, 2²⁰ iterations per chunk (~20 integer ops per iteration) | M iterations/s |
| `cpu.fp.1t`, `cpu.fp.mt` | Mandelbrot tiles 64×64, double precision, up to 256 iterations per pixel (~7 FLOP per iteration) | M iterations/s |
| `cpu.simd.mt` | `Vector<float>` fused multiply-add over a 16 KB array (L1-resident), 8 accumulators; 2 FLOP per element | GFLOPS |
| `mem.read` / `mem.write` | 512 MB block split between threads; 256-bit loads into 4 accumulators / 256-bit stores | GB/s |
| `mem.copy` | 2 × 256 MB, `Buffer.MemoryCopy` per thread slice; bytes copied counted once | GB/s |
| `mem.latency` | Dependent pointer chase over a random cyclic chain of 64-byte lines in 256 MB, regular 4 KB pages (TLB misses included) | ns |
| `cache.l1/l2/l3.read` | Same read kernel; per-thread block = ½ L1d, ½ L2, or ½ of all L3 divided by threads (≥ 2 × L2) | GB/s |
| `cache.l1/l2/l3.latency` | Pointer chase in ½ L1d, ½ L2, ½ of one L3 instance (≥ 4 × L2) | ns |
| `disk.seq.write` / `disk.seq.read` | 1 MiB blocks, unbuffered (`FILE_FLAG_NO_BUFFERING`) and write-through, over a temporary file (default 1 GB, filled with random data) | MB/s |
| `disk.4k.read` / `disk.4k.write` | 4 KiB random offsets, queue depth 1, one thread | MB/s |
| `disk.4k.read.t8` | 4 KiB random reads, 8 threads each with its own handle (QD 1 per thread) | MB/s |

Cache sizes come from `GetLogicalProcessorInformationEx`. The disk test never runs if less than file size + 2 GB
would remain free, and deletes its file afterwards.

## Faster or slower than usual

A run is compared with the median of the last five earlier ones on the same processor (for the graphics tests: the same card) and the
same method version. Runs on battery or with 10 % or more load by other programs are left out while there are others. The change of a
category is the geometric mean over its tests. It counts only when it is larger than all of these: 5 % (8 % with one or two earlier
runs), the farthest any of the earlier runs was from their median, and half of the average spread inside this run. The reasons listed
are circumstances measured with the run and differences to the last fair one; that they are the cause is likely, not proven.

What looks slower is measured once more in the same run, and of every test the faster result stays: a disturbance can only make a test
slower. Without that, 5 of 27 runs on three servers of GitHub were called slower although nothing had changed (`tools/dev/pc/bench.cs.txt`).
On a calm one the overall score of seven runs in a row stayed within 1 %, in a disturbed one single categories were up to 20 % off.

## Volt Score (formula v1)

```
category score = 1000 × exp( mean( ln(r_i) ) )      over all tests of the category
r_i = result / reference          (higher-is-better tests)
r_i = reference / result          (latency tests)
overall = same formula over CPU + memory + cache tests (disk excluded: it depends on the chosen drive)
```

A score is shown only when every test of its category produced a result.

### Reference machine (= 1000)

AMD Ryzen 5 3600 (6C/12T, Zen 2, 2 × 16 MB L3), ASUS PRIME B450M-K, 24 GB DDR4-3200 (16 + 8 GB, dual channel),
NVMe PCIe 3.0 SSD (ARDOR GAMING 512 GB), Windows 11 Pro 24H2 (26100), .NET 10.0.2, power plan
"AMD Ryzen High Performance", normal user.

| Test | Reference median |
|---|---|
| cpu.int.1t | 444 M it/s |
| cpu.int.mt | 3000 M it/s |
| cpu.fp.1t | 412 M it/s |
| cpu.fp.mt | 4600 M it/s |
| cpu.simd.mt | 435 GFLOPS |
| mem.read / write / copy | 38.0 / 17.5 / 18.8 GB/s |
| mem.latency | 102.7 ns |
| cache.l1 read / latency | 945 GB/s / 0.96 ns |
| cache.l2 read / latency | 745 GB/s / 2.85 ns |
| cache.l3 read / latency | 580 GB/s / 10.75 ns |
| disk seq write / read | 2020 / 2100 MB/s |
| disk 4K read / 4K read ×8 / 4K write | 35 / 250 / 60 MB/s |

Repeat runs on the reference machine land within about ±2 % of 1000 per category.

## Known limits

* Kernels are written in C# and compiled by the .NET JIT; a newer runtime can change results. That is why the
  runtime version is part of every report.
* Memory latency with 4 KB pages includes TLB misses and is higher than "large page" figures of other tools.
* **Drive speed page**: overlapped, unbuffered, write-through requests on a preallocated 1 or 4 GiB file of random data, one thread,
  queue depth 8, 1, 32 and 1; best of three runs of 3 s; writing stops after two passes over the file. Same method as DiskSpd.
* The disk test measures the file system on that volume, including encryption (BitLocker) if enabled.
* Background programs, power plan, laptop power source and temperature change results. Volt records them in the
  configuration snapshot but does not correct for them.


## GPU rasterisation tests (added in 0.6)

| Test | What it does | Unit | Reference (RX 6700 XT) |
|---|---|---|---|
| `gpu.fill` | 256 full-screen triangles per batch into a 4096×4096 RGBA8 render target, opaque, trivial pixel shader | GPix/s | 55 |
| `gpu.tris` | 8 draws of 1,048,576 small (~8 px) triangles generated from `SV_VertexID`, no vertex buffers | GTri/s | 1.68 |

Both run through Direct3D 11 on the same device as the compute tests and finish every batch with an event query, so
the time includes all GPU work. Fill rate on modern GPUs is often limited by memory bandwidth for RGBA8 targets rather
than by the number of ROPs; the value is meant for comparing runs of the same PC, not for spec-sheet numbers.

| `gpu.d3d12.fp32` | The `gpu.fp32` shader submitted through a Direct3D 12 compute queue (root UAV + root constants, fence wait per batch) | GFLOPS | 9320 |

`gpu.fill` varies more between runs (about ±6 %) than the other GPU tests because the memory clock of the card ramps
with load; run the benchmark twice and compare medians. `gpu.d3d12.fp32` vs `gpu.fp32` shows the difference between the
Direct3D 12 and Direct3D 11 paths of the driver for the same work (on the reference card D3D12 is about 1.5 % faster).
