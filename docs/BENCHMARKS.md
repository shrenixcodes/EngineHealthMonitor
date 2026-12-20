# Benchmarks

Performance and resource use of the analysis core and the published exe. All numbers were
measured on one laptop, so treat them as indicative rather than exact.

## Test machine

| Item | Value |
| --- | --- |
| OS | Windows 11 Home |
| CPU | Intel Core i5-12450H (12 logical cores) |
| RAM | 7.7 GB |
| SDK | .NET SDK 8.0.428 |
| Build | Release |
| Power | Laptop on mains |

Timings vary noticeably between runs on this laptop (turbo and background load), so ranges are
given where there is more than one run. Memory figures are much more stable than times.

## Datasets

| Dataset | Engines x days | Readings | Notes |
| --- | --- | --- | --- |
| `data/fleet-5engines-7days-seed7.csv` | 5 x 7 | 50,400 | Committed sample |
| Stress file | 20 x 60 (seed 42) | 1,728,000 | 138 MB CSV, made by the app's generator, not committed |

## Method

- **Core library:** a console harness calls `SensorCsv.ReadByEngine`, then `EngineAnalyzer.Analyze`,
  and records wall time per step and the peak working set. It was run twice on the stress file.
- **Per detector:** `DetectionPipeline` run with a single detector on the stress file, recording
  wall time and process CPU time.
- **Published exe:** a PowerShell script launches the single-file exe with a CSV, polls every
  0.5 s until CPU time has stopped rising for 3 s, then reads the peak working set and total
  processor time.
- **Low-end simulation:** the environment variables `DOTNET_PROCESSOR_COUNT=2` and
  `DOTNET_GCHeapHardLimit=0x40000000` (1 GB managed heap).
- **Unit tests:** 107 tests run in about 2 s.

## Results

### Core library, stress file (1.73M readings)

| Run | Load | Analysis | Peak working set |
| --- | --- | --- | --- |
| 1 | 3.43 s | 7.33 s | 348 MB |
| 2 | 1.97 s | 4.52 s | 334 MB |

Output was identical in both runs: 108,692 anomalies, 54 diagnoses, 29 predictions, combined
false-positive rate 0.0078%.

### Per detector, stress file

| Detector | Wall time | CPU time | Anomalies |
| --- | --- | --- | --- |
| Rolling z-score | 0.42 s | 1.0 s | 95,218 |
| ML.NET IID spike | 4.75 s | 36.1 s | 41,254 |
| Static limits | 0.36 s | 3.4 s | 13,792 |

ML.NET is roughly 85-90% of detection CPU. That is why low-resource mode drops it.

## Optimisation history

Core benchmark, stress file:

| Stage | Analysis | Peak memory | Change |
| --- | --- | --- | --- |
| Original | 5-6 s (load ~2.5 s) | ~1.1 GB | |
| Review round | 3.3-3.8 s | ~470 MB | Pre-grouped engines, capped parallelism, one reused ML.NET row object, streaming generator |
| Memory round | similar | ~385 MB | `SensorReading` as a readonly record struct with float fields, `FaultType` as a byte |
| Today | 4.5-7.3 s (noisy machine) | 334-348 MB | |

The memory round changed the anomaly count from 108,695 to 108,692 (float rounding at a
threshold). Diagnoses and predictions did not change. The "today" analysis times are higher than
the review-round figures; the spread between the two runs above (4.52 s and 7.33 s) shows how
much this laptop varies, so no speed regression is claimed or ruled out from them.

## Low-end results

![Turning on low-resource mode: the analysis re-runs without ML.NET and combined detection stays at 100%](screenshots/low-resource-mode.gif)

Published exe, measured as described above.

| Scenario | Before tuning | Normal mode | Low-end, low-resource mode |
| --- | --- | --- | --- |
| Idle, no file | 111 MB, 0.6 s | 67 MB, 0.6 s | 66 MB, 0.3 s |
| 7-day sample (50k) | 174 MB, 2.7 s | 125 MB, 1.8 s | 107 MB, 0.9 s |
| 1.7M readings | 517 MB, 30.2 s | 368 MB, 24.0 s | 372 MB, 5.0 s (settled 5.3 s) |

Cells show peak working set and total processor time. On the 1.7M-reading file, low-resource
mode cuts CPU time by about 80% (24.0 s to 5.0 s). Low-resource mode switches on automatically
when `ProcessorCount <= 2` or available memory is under 4 GB, and can be toggled from the File menu.

### Runtime settings and why

| Setting | Reason |
| --- | --- |
| Uncompressed single-file | Assemblies are memory-mapped instead of unpacked into RAM (idle working set ~109 MB to ~55 MB). The cost is a ~280 MB exe instead of ~97 MB. |
| ReadyToRun | Less JIT CPU at start |
| TieredPGO off | No profile-collection pass at runtime, so less background JIT work |
| Concurrent GC off | No background GC thread competing for a core |
| `System.GC.ConserveMemory=7` | Compacts the heap more readily instead of letting it grow |
| Detection parallelism | `MaxDegreeOfParallelism = cores - 1`, leaving one core for the UI |
| Workstation GC | One heap; the default for desktop apps and much smaller than server GC |

Eight publish variants were compared side by side before the final one was chosen.

## Reproduce

1. Publish: `dotnet publish src/EngineHealth.App -c Release -p:PublishProfile=win-x64`.
2. Generate the stress file in the app: File > Generate sample data, 20 engines, 60 days,
   seed 42.
3. For the low-end runs, set `DOTNET_PROCESSOR_COUNT=2` and `DOTNET_GCHeapHardLimit=0x40000000`
   before launching the exe.
4. Run the tests with `dotnet test` (107 tests, about 2 s).
