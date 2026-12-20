<img src="branding/logo.svg" width="96" height="96" alt="Engine Health Monitor logo">

# Project summary

A portfolio and resume kit for Engine Health Monitor. This is a personal project built on
synthetic data. It has not been used on real engines.

![Demo: generating a fleet, stepping through the engines and tabs](screenshots/demo.gif)

More recordings: [dashboard](screenshots/dashboard.gif), [troubleshooting](screenshots/troubleshooting.gif),
[low-resource mode](screenshots/low-resource-mode.gif).

## One-line description

A C#/.NET 8 desktop app that reads diesel genset sensor logs and produces anomaly alerts,
guided troubleshooting and "time to critical" maintenance forecasts.

## Project at a glance

| | |
| --- | --- |
| Type | Windows desktop app (WinForms) with a UI-free core library |
| Stack | C#, .NET 8, ML.NET, ScottPlot, CsvHelper, xUnit |
| Size | ~3,800 lines of C# in `src/`, ~1,300 in `tests/` (measured, excluding bin/obj) |
| Tests | 107 unit tests, about 2 s |
| CI | GitHub Actions: build and test on push, release workflow with pinned actions |
| Deliverable | Single-file self-contained exe, plus HTML report and `anomalies.csv` export |

## Problem and approach

Engine logs hold thousands of readings per day, and a person cannot watch them. The app runs
three detectors (rolling z-score, ML.NET spike detection, static limits) over six health
channels, merges the alarms, and matches them against an editable rules file to suggest a likely
cause and an ordered list of checks. A load-compensated regression estimates how long a drifting
sensor has left before its critical limit. A synthetic generator with ground-truth fault labels
lets the app score its own detectors.

## Key results

| Area | Result |
| --- | --- |
| Fault detection | 100% of fault episodes detected over 20 seeds (100 engines, 80 faults, 300 sensor glitches) |
| False alarms | 0.0075% of healthy engine-minutes |
| Diagnosis | 80/80 faulty engines diagnosed correctly by the rules |
| Healthy engines | 19/20 reference engines clean (one weak-trend false positive, documented) |
| Scale | 1.7M readings analysed in about 5-7 s with ~340 MB peak memory |
| Memory | Peak RAM cut by about 70%, from ~1.1 GB to ~340 MB |
| Low-end PCs | Low-resource mode cuts CPU time by about 80% (24.0 s to 5.0 s) on a simulated 2-core, 1 GB machine |

Details: [BENCHMARKS.md](BENCHMARKS.md) and the evaluation tables in [../README.md](../README.md).

## Resume bullets

- Built a C#/.NET 8 WinForms app that turns diesel genset sensor logs into alarms, troubleshooting steps and maintenance forecasts.
- Combined a rolling z-score, ML.NET spike detection and static limits, detecting 100% of 80 injected faults at a 0.0075% false-positive rate.
- Designed a load-compensated regression that estimates hours to a critical limit without false trends from the daily load cycle.
- Wrote 107 xUnit tests and a GitHub Actions pipeline that builds, tests and publishes a single-file exe.
- Profiled and cut peak memory from ~1.1 GB to ~340 MB on a 1.7M-reading log by restructuring data handling and the reading model.
- Added a low-resource mode for 2-core PCs that cut analysis CPU time by about 80% (24 s to 5 s).

## Short version

- Built a .NET 8 desktop app for diesel genset health monitoring: anomaly detection (ML.NET), rule-based diagnosis (80/80 correct) and regression-based failure forecasts, tested with 107 xUnit tests and CI.
- Profiled the analysis on 1.7M readings, cutting peak memory about 70% (1.1 GB to ~340 MB) and adding a mode that cuts CPU about 80% on low-end PCs.

## Skills and keywords

C#, .NET 8, WinForms, ML.NET, ScottPlot, CsvHelper, xUnit, GitHub Actions, CI/CD, anomaly detection,
predictive maintenance, time-series analysis, linear regression, rule-based diagnosis, condition
monitoring, synthetic data generation, performance profiling, memory optimisation, ReadyToRun,
garbage collection tuning, unit testing, single-file deployment.

## Interview talking points

1. **Load-compensated regression.** A genset's temperatures follow its daily load cycle, and a plain
   line through 24 h can reach R² of about 0.6 on a healthy engine. Fitting `value = a + b*time + c*load`
   removes that, and R² then measures only what load cannot explain. The fit is skipped when time and
   load move together, because it cannot tell degradation from a load ramp.
2. **Isolated-spike rule.** A sensor glitch (wiring) and an injector misfire both look like a spike. A
   glitch stands alone: normal neighbours, no other alarm on that sensor within 6 h, none on other
   sensors within 5 min. Repeating spikes are treated as a mechanical fault.
3. **Evaluation against ground truth.** The generator labels every fault, so the app reports per-fault
   detection rate, time to detection and false-positive rate for each detector. This showed the
   statistical detectors miss slow drift, which is why the trend predictor exists.
4. **Core/UI split.** All logic is in a plain `net8.0` library tested without Windows. The WinForms
   layer only runs the analysis on a background thread and draws results.
5. **Low-resource mode.** Profiling showed the ML.NET detector took roughly 85-90% of detection CPU
   while adding little the other detectors did not catch. Dropping it on weak machines cut CPU by
   about 80%. It stays on by default on normal machines because ML.NET detection was part of the original spec.
6. **Honest limits.** One of 20 healthy engines produced a false trend because the R² cut-off of
   0.5 is a trade-off between early warning and false alarms. Float readings changed the anomaly
   count by 3 out of ~108,700, which I checked and documented rather than hid.

## Links

- Repository: https://github.com/shrenixcodes/EngineHealthMonitor
- [README](../README.md)
- [Design decisions](../DECISIONS.md)
- [Testing](TESTING.md)
- [Requirements](REQUIREMENTS.md)
- [Benchmarks](BENCHMARKS.md)
