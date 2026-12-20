<p align="center">
  <img src="docs/branding/logo.svg" width="128" height="128" alt="Engine Health Monitor logo: a gear with a heartbeat line">
</p>

# Engine Health Monitor

[![CI](https://github.com/shrenixcodes/EngineHealthMonitor/actions/workflows/ci.yml/badge.svg)](https://github.com/shrenixcodes/EngineHealthMonitor/actions/workflows/ci.yml)
![.NET 8](https://img.shields.io/badge/.NET-8.0-512BD4)
![Platform: Windows](https://img.shields.io/badge/platform-Windows-0078D6)
![Tests: 107 passing](https://img.shields.io/badge/tests-107%20passing-2E9E44)
![ML.NET](https://img.shields.io/badge/ML.NET-anomaly%20detection-1F4E79)

A Windows desktop app in C#/.NET 8 that turns diesel genset sensor logs into anomaly alerts,
guided troubleshooting and "time to critical" maintenance forecasts.

**At a glance:** 100% fault detection with 0.0075% false alarms on a 20-fleet benchmark ·
correct diagnosis on 80 of 80 faulty engines · 1.7 million readings analysed in about 5 s ·
runs on 2-core, low-RAM PCs.

[Quick start](#run-and-build) · [How it works](#how-it-works) · [Results](#evaluation-results) ·
[Documentation](#documentation) · [Design decisions](DECISIONS.md)

![Demo: generating a 5-engine fleet, stepping through the engines, then the Troubleshooting, Predictions and Evaluation tabs](docs/screenshots/demo.gif)

*Generating a 14-day, 5-engine fleet, analysing it, and walking through each engine and tab (real
time, about 35 s).*

## Features

- **Load or generate data.** Open minute-by-minute engine logs from CSV, or generate a realistic
  synthetic fleet with injected faults (reproducible from a seed).
- **Anomaly detection.** A rolling z-score, ML.NET spike detection and static warning/critical
  limits run on six health channels per engine. Results are merged and severity-graded.
- **Dashboard.** One chart per sensor, with anomalies as red markers, limit lines and the trend
  projection, plus a colour-coded 0–100 health score per engine.
- **Guided troubleshooting.** Flagged behaviour is matched against an editable rules file to show
  the likely cause, the evidence and an ordered list of checks.
- **Predictive maintenance.** A load-compensated degradation trend per sensor gives estimates such
  as "Oil pressure reaches critical in ~13 operating hours", with R² confidence. Poor fits are hidden.
- **Detector evaluation.** Using the generator's ground-truth labels, the app scores each detector's
  per-fault detection rate, false-positive rate and mean time to detection.
- **Reporting.** Exports a self-contained HTML report (fleet summary, diagnoses, predictions,
  anomaly episodes, evaluation) plus `anomalies.csv`.
- **Desktop basics.** Async loading with a progress bar, clear error dialogs that give the line
  number of a bad CSV row, drag-and-drop, and a single-file self-contained exe.
- **Runs on low-end PCs.** A compact data model, reused charts and tuned runtime settings keep it
  small. A low-resource mode, switched on automatically on weak machines, skips the
  CPU-heavy ML.NET detector.

| Dashboard | Troubleshooting |
| --- | --- |
| ![Dashboard: scrolling through all eight sensor charts of an engine with falling oil pressure, toggling info-level anomalies, then an engine with an exhaust temperature trend](docs/screenshots/dashboard.gif) | ![Troubleshooting tab: each engine's diagnosis, evidence and recommended checks](docs/screenshots/troubleshooting.gif) |
| **Predictions** | **Evaluation** |
| ![Predictions tab](docs/screenshots/predictions.png) | ![Evaluation tab](docs/screenshots/evaluation.png) |

## How it works

### Data

One CSV row per operating minute:

```
Timestamp,EngineId,Rpm,LoadPercent,CoolantTempC,OilPressureBar,OilTempC,ExhaustGasTempC,VibrationMmS,FuelRateLph,FaultLabel
2025-03-03T00:00:00,GEN-01,1502.6,48.2,84.42,4.485,93.41,426.9,2.507,125.2,None
```

`FaultLabel` is optional. The generator writes it as ground truth. Detection never reads it;
only the evaluation does.

The **synthetic generator** models a 1500 rpm genset. Load follows a daily duty cycle with
slow random wander. Temperatures follow load through a ~30-minute thermal lag, EGT and fuel
rate scale with load, and oil pressure drops as the oil heats. Each faulty engine develops one
fault 36–60 h before the end of the log:

| Fault | Signature |
| --- | --- |
| CoolantLeak | coolant temperature drifts up ~0.45 °C/h |
| OilPumpWear | oil pressure falls ~0.055 bar/h while oil temperature rises |
| BearingWear | vibration trends up with increasingly frequent, larger spikes |
| InjectorFault | EGT spikes, and fuel rate creeps up at the same load |
| SensorGlitch | a single wild sample (×1.5–2 or ×0.1–0.4) with normal neighbours |

### Anomaly detection

Three detectors share an `IAnomalyDetector` interface and run in parallel per engine and sensor:

- **Rolling z-score:** mean and standard deviation of the previous 60 readings; |z| > 3 is Info,
  |z| ≥ 6 is Warning.
- **ML.NET IID spike detector** (`Microsoft.ML.TimeSeries`): 99% confidence, 60-point history; a
  p-value ≤ 1e-4 is Warning.
- **Static limits** from `rules/sensor-limits.json`: Warning and Critical.

Anomalies on the same engine, sensor and minute are merged into one record that keeps the
highest severity and the names of every detector that fired (for example `Limits+ZScore`).

### Troubleshooting rules

`rules/troubleshooting.json` holds 11 rules. Each one has conditions on a sensor (or `any`)
with a direction: `high`, `low`, `normal`, `rising`, `falling`, `spike` or `isolatedSpike`.
All conditions in a rule must hold. Edit the file and press **F5** to re-run; nothing needs
recompiling.

```json
{
  "id": "OIL-01",
  "title": "Oil pressure falling while oil temperature rises",
  "conditions": [
    { "sensor": "OilPressureBar", "direction": "falling" },
    { "sensor": "OilTempC", "direction": "rising" }
  ],
  "likelyCause": "Oil pump wear or low oil level",
  "checks": [ "Check oil level on the dipstick", "Check the oil filter differential pressure", "..." ],
  "severity": "Critical"
}
```

An **isolated spike** must stand at least 20% away from its neighbours while they stay normal.
There must also be no other alarm on that sensor within ±6 h and none on any other sensor within
±5 min. This is how a wiring fault is told apart from a misfiring injector, whose spikes repeat.

### Predictive maintenance

Genset temperatures follow the daily load cycle, and a straight line fitted through 24 h of
such a cycle can reach R² ≈ 0.6 with nothing wrong. Each trend is therefore fitted
*load-compensated*:

```
value ≈ a + b·time + c·load        (least squares on 30-minute bucket medians, last 24 h)
```

R² is the share of the variation *left after load* that the time trend explains. When R² ≥ 0.5
and the slope heads towards a critical limit, the fit is projected forward. The projection uses
the worst load seen in the window, because the engine will see that load again within a day:

```
hours to critical = (critical limit − value now at worst load) / b
```

Fits with R² < 0.5 are hidden, as are crossings more than 30 days out. Confidence is High for
R² ≥ 0.8 and Medium otherwise. The projection is drawn as a dashed line on the chart.

### Health score

Each engine's score is calculated as:

```
health = clamp(100 − anomaly penalty − limit penalty − trend penalty, 0, 100)

anomaly penalty = min(50, Σ over the last 24 h of: 0.05 per Info, 0.5 per Warning, 2 per Critical)
limit penalty   = worst sensor now (median of last 15 min):
                  0 when normal, 20 → 50 across the warning band, 50 at or past critical
trend penalty   = 30 × (1 − hours to critical of the soonest prediction / 168), floored at 0
```

The score is **green** from 80, **amber** from 50 to 79 and **red** below 50. The weights are
deliberately lopsided. Info flags are common noise (a 3σ threshold on six channels), so 70 of
them a day should barely move the score. A Critical alarm should, and so should a limit
crossing predicted within days.

## Evaluation results

The tables below come from the app's Evaluation tab and the same Core code, run over 20 seeds
of the default fleet (5 engines × 14 days, so 100 engines with 80 faults and 300 sensor glitches).
A fault counts as detected when a Warning or Critical alarm fires on a sensor that fault affects
while it is active. The false-positive rate is the share of healthy engine-minutes with an alarm.

| Detector | CoolantLeak | OilPumpWear | BearingWear | InjectorFault | SensorGlitch | Overall | False-positive rate |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Rolling z-score | 0/20 | 0/20 | 20/20 · 7.3 h | 20/20 · 0.9 h | 300/300 · 0 min | 89.5% | 0.0002% |
| ML.NET spike | 0/20 | 1/20 | 20/20 · 6.3 h | 20/20 · 0.9 h | 300/300 · 0 min | 89.7% | 0.0075% |
| Static limits | 20/20 · 21.4 h | 20/20 · 27.8 h | 20/20 · 17.2 h | 20/20 · 7.4 h | 130/300 · 0 min | 55.3% | 0% |
| **Combined** | **20/20 · 21.4 h** | **20/20 · 27.4 h** | **20/20 · 6.3 h** | **20/20 · 0.9 h** | **300/300 · 0 min** | **100%** | **0.0075%** |

*Cells show detected / episodes and the mean time from fault onset to the first alarm.*

- The statistical detectors catch sudden events (glitches, injector spikes, bearing impacts)
  within minutes, but they are blind to slow drift by design.
- Slow drifts (coolant leak, oil pump wear) are only caught when a limit is crossed, about a
  day after onset. The trend predictor covers this gap: it reports the drift and the expected
  crossing time while the engine is still inside its limits.
- The troubleshooting rules diagnosed the correct fault on **80 of 80** faulty engines.
- **Known false positive:** 1 of the 20 healthy reference engines (seed 5) showed weak
  load-compensated drifts (R² 0.54 and 0.58). These triggered the coolant-leak rule and two
  low-confidence predictions 290+ h out. The R² ≥ 0.5 cut-off is a deliberate trade-off between
  early warning and false alarms.

## Architecture

```mermaid
flowchart LR
    CSV[(CSV log)] --> Reader[SensorCsv]
    Gen[SyntheticDataGenerator] --> Reader
    Reader --> Analyzer[EngineAnalyzer]

    subgraph Core["EngineHealth.Core (net8.0, no UI)"]
        Analyzer --> Pipeline[DetectionPipeline]
        Pipeline --> Z[RollingZScoreDetector]
        Pipeline --> ML[MlNetSpikeDetector]
        Pipeline --> L[StaticLimitDetector]
        Z & ML & L --> Merge[AnomalyMerger]
        Merge --> Eval[DetectorEvaluator]
        Merge --> Health[HealthScoreCalculator]
        Merge --> Rules[RuleEngine]
        Analyzer --> Trend[TrendAnalyzer] --> Predict[MaintenancePredictor] --> Health
        Trend --> Rules
        Eval & Health & Rules & Predict --> Result[AnalysisResult]
        Result --> Report[HtmlReportWriter / AnomalyCsvWriter]
    end

    Config[(rules/*.json)] --> L & Rules
    Result --> UI["EngineHealth.App (WinForms + ScottPlot)"]
```

All logic lives in `EngineHealth.Core`, which targets plain `net8.0` and is tested without
Windows. `EngineHealth.App` is a thin WinForms layer that runs the analysis on a background
thread and renders the result.

```
src/EngineHealth.Core/          models, CSV I/O, generator, detection, evaluation, rules, prediction, reporting
src/EngineHealth.App/           WinForms UI
tests/EngineHealth.Core.Tests/  xUnit tests
data/                           sample logs (7-day and 3-day fleets)
rules/                          sensor-limits.json, troubleshooting.json
docs/screenshots/               GIFs and screenshots used in this README
docs/branding/                  logo (SVG source, PNGs) and the GitHub social preview image
```

## Run and build

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) on Windows.

```powershell
dotnet run --project src/EngineHealth.App            # then File › Open CSV, or File › Generate sample data
dotnet run --project src/EngineHealth.App -- data/fleet-5engines-7days-seed7.csv   # open a log at startup
dotnet test                                          # Core tests
```

Publish a single-file, self-contained exe (no .NET install needed on the target machine):

```powershell
dotnet publish src/EngineHealth.App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
# or: dotnet publish src/EngineHealth.App -p:PublishProfile=win-x64
```

The exe (about 280 MB, uncompressed and precompiled so it starts and runs lighter on low-end
PCs) lands in `src/EngineHealth.App/bin/Release/net8.0-windows/win-x64/publish/`, next to an
editable copy of `rules/`. Built-in copies of the rules are embedded, so the exe also runs on its
own. GitHub Actions builds and tests every push (`ci.yml`), and publishes the exe to a GitHub
Release when a `v*` tag is pushed (`release.yml`).

## Running on low-end PCs

Measured on the published exe. "Low-end" is simulated with `DOTNET_PROCESSOR_COUNT=2` and a 1 GB
managed-heap limit, which also turns low-resource mode on automatically.

| Scenario | Before tuning (RAM peak · CPU) | Normal mode | Low-end, low-resource mode |
| --- | --- | --- | --- |
| Idle, no file | 111 MB · 0.6 s | 67 MB · 0.6 s | 66 MB · 0.3 s |
| 7-day sample (50k readings) | 174 MB · 2.7 s | 125 MB · 1.8 s | 107 MB · 0.9 s |
| 20 engines × 60 days (1.7M readings) | 517 MB · 30.2 s | 368 MB · 24.0 s | 372 MB · 5.0 s |

![Turning on low-resource mode from the File menu: the analysis re-runs without the ML.NET detector and the Evaluation tab still shows 100% combined detection](docs/screenshots/low-resource-mode.gif)

CPU is total processor time across all cores. Low-resource mode (File menu) uses the z-score and
limit detectors only. On the 20-fleet evaluation those two already catch every fault and glitch
with fewer false alarms, so the main loss is the ML.NET row in the Evaluation tab. How each
setting was chosen is in [DECISIONS.md](DECISIONS.md#low-resource-tuning).

## Testing

107 xUnit tests cover the Core library (CSV, generator, detectors, evaluation, rules, prediction,
health score, reporting) and all pass in about 2 s, locally and on GitHub Actions. On top of that
come the 20-seed accuracy evaluation above, a 1.7M-reading stress run, a simulated low-end run and
a manual UI checklist. The full inventory is in [docs/TESTING.md](docs/TESTING.md).

## Documentation

| Document | Contents |
| --- | --- |
| [docs/REQUIREMENTS.md](docs/REQUIREMENTS.md) | Functional and non-functional requirements, each traced to code and to the test or check that verifies it |
| [docs/TESTING.md](docs/TESTING.md) | Every unit test and what it checks, accuracy evaluation, stress tests, manual UI checklist, what is not tested |
| [docs/BENCHMARKS.md](docs/BENCHMARKS.md) | Test machine, method, speed and memory results, optimisation history, low-end results, how to reproduce |
| [docs/PROJECT_SUMMARY.md](docs/PROJECT_SUMMARY.md) | One-page summary: key results, skills and talking points |
| [DECISIONS.md](DECISIONS.md) | Design choices and the reasoning behind them |

## Tech stack

- C# 12 / .NET 8, nullable reference types, warnings as errors
- WinForms with ScottPlot 5 for charts
- ML.NET (`Microsoft.ML.TimeSeries`) for IID spike detection
- CsvHelper for CSV I/O, System.Text.Json for the config files
- xUnit for tests; GitHub Actions for CI and releases

## Why I built this

Predictive maintenance on power systems comes down to spotting a developing fault early enough
to plan the fix instead of reacting to a shutdown. A genset that loses oil pressure overnight
costs far more than one whose pump wear was spotted a day earlier. I wanted to build the whole
loop on realistic reciprocating-engine data: raw sensor logs, then anomaly detection, then a
diagnosis a technician can act on, then a forecast someone can schedule around. I also wanted
to prove the detectors work against ground truth rather than just plotting red dots. The result
is a Windows tool, written in C# with ML.NET, that covers that loop and can be shipped as a
single exe.

## Known limitations

- The data is synthetic. Real engines bring sensor dropouts, changing ambient conditions,
  maintenance resets and multi-fault interactions that the generator does not model.
- Trends are linear over 24 h. Degradation that accelerates (as bearing damage does) will
  reach its limit sooner than the projection says.
- Detection thresholds and rule windows are tuned on the synthetic fleet, not on field data.

## Who this is for

- **Engineers and students** curious how condition monitoring works end to end: data, detection,
  diagnosis, forecast, and honest evaluation against ground truth.
- **.NET developers** looking for a worked example of ML.NET time-series detection, ScottPlot
  charts in WinForms, a UI-free core library with xUnit tests, and tuning a desktop app for
  low-memory machines.
- **Anyone who needs realistic genset test data.** The generator writes labelled CSV logs with
  injected faults from a seed, which you can use with your own tools.

## Feedback and contributing

Issues and pull requests are welcome, whether it is a bug, an idea for a new fault type or rule,
or real-world experience that would make the generator more realistic. Troubleshooting rules
live in [`rules/troubleshooting.json`](rules/troubleshooting.json), so new diagnoses can be added
without touching C#.

If you found this useful or interesting, a star helps other people find it.
