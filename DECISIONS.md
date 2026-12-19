# Design decisions

Choices made where the brief was open, with the reasoning, so they can be revisited.

## Data and CSV

- **CsvHelper 34 low-level API.** CsvHelper 34 replaced `ClassMap`/`CsvConfiguration` with
  generated, attribute-based mappers. `SensorCsv` uses the reader/writer field API directly
  instead: the model stays free of CSV attributes, columns are matched by header name, and
  every parse error reports the exact line number.
- **FaultLabel is optional** when loading. Real field logs have no ground truth; such files
  still load and analyse, the Evaluation tab just reports that there are no labels.
- **Timestamps** are written as `yyyy-MM-ddTHH:mm:ss` (local engine time, no zone). A few
  common variants (space separator, no seconds) are accepted on read.
- **Committed samples** are the 7-day and 3-day files in `data/`. The default 14-day,
  5-engine log is about 8 MB, so it is generated on demand from the app (seed 42) rather
  than committed.

## Synthetic generator

- Engines are named `GEN-01…`. The first engine is always healthy as a fleet reference; each
  other engine develops one degradation fault 36–60 h before the end of the log, with the
  fault type order shuffled by the seed. This keeps every fault type present in the default
  5-engine fleet, which the evaluation needs.
- Degradation faults stay active until the end of the log (the engine has not been repaired
  yet), so the predictive view has a live trend to extrapolate.
- Each engine gets 3 sensor glitches placed before any degradation starts, so every minute
  carries exactly one ground-truth label.
- Base operating point is a 1500 rpm (50 Hz) genset with a daily load cycle; temperatures
  follow load through a ~30 min first-order thermal lag, and oil pressure falls as oil
  temperature rises.

## Detection and evaluation

- **Static limits live in `rules/sensor-limits.json`**, next to the troubleshooting rules, so
  all behaviour that can be tuned without recompiling sits in one folder. Values are for a
  ~1 MW, 1500 rpm genset; vibration bands follow ISO 10816-style zone boundaries.
- **Detection runs on six health channels** (coolant, oil pressure, oil temperature, EGT,
  vibration, fuel rate). Rpm and load are operating conditions; they are charted and used by
  the rules but never raise alarms themselves.
- **Severity mapping.** Rolling z-score: |z| > 3 is Info, |z| ≥ 6 is Warning. ML.NET IID spike:
  an alert is Info, an alert with p ≤ 1e-4 is Warning. Static limits give Warning/Critical
  directly. When several detectors flag the same minute they are merged into one anomaly
  with the highest severity and a combined detector name such as `Limits+ZScore`.
- **Evaluation counts alarms (Warning and above), not Info.** At 3σ on six noisy channels,
  Info flags fire on roughly 5% of healthy minutes by chance, which would make every fault
  look "detected" within minutes. Using Warning+ keeps the false-positive rate meaningful
  (about 0.01% of healthy minutes on the default fleet).
- **A fault episode is detected** only by an alarm on a sensor that fault physically affects
  (e.g. oil pressure or oil temperature for oil pump wear), raised while the episode is
  running. Sensor glitches accept any channel, within ±1 minute of the glitch.
- **False-positive rate** is per engine-minute: healthy minutes with at least one alarm,
  divided by all healthy minutes.

## Trends, prediction and health

- **Trends are load-compensated.** A genset's temperatures follow its daily load cycle, and a
  straight line through 24 h of a daily cycle can reach R² ≈ 0.6 with no fault at all. The
  trend model is `value = a + b·time + c·load`, fitted on 30-minute bucket medians (which
  also ignore single-sample glitches). The reported R² is the share of the variation *left
  after load* that the time trend explains. A healthy engine stays well below 0.5.
- **Projection uses the worst load of the last 24 h.** The time-to-critical is computed at
  the observed min or max load, whichever is closer to the limit, because the engine will
  see that load again within a day.
- **Predictions are dropped** when R² < 0.5, when the trend moves away from the only limit,
  or when the crossing is more than 30 days out. High confidence means R² ≥ 0.8.
- **Health score has a trend term.** Besides recent anomalies and the current distance to
  limits, the soonest reliable prediction costs up to 30 points (fading to 0 at a week).
  Without it, an engine 36 h from a bearing limit still scored "Good".

## Troubleshooting rules

- **Two directions were added** to the brief's high/low/rising/falling/spike:
  `normal` (inside the warning limits, needed for "rising at normal load") and
  `isolatedSpike` (the sensor-glitch case). `spike` means 3 or more statistical alarms in
  the last 24 h.
- **`sensor: "any"`** makes a condition match whichever monitored sensor satisfies it.
- **An isolated spike** must be a Warning+ alarm from a statistical detector, stand at least
  20% off the median of its 5+5 neighbouring samples while those neighbours stay within 10%
  of it, have no other alarm on the same sensor within ±6 h, and no alarm on any other sensor
  within ±5 min. The wide same-sensor window stops intermittent injector or bearing spikes
  from being mistaken for wiring faults.
- **Time windows.** Trends, high/low and repeated spikes use the last 24 h. Isolated spikes
  are searched across the whole log, since a glitch days ago still warrants a wiring check.
- **Load limits** (90% warning) exist only so rules can say "high load" or "normal load".
  Load itself never raises alarms.

## User interface

- **Layout is built in code**, not with Designer files: the whole UI is readable in
  `MainForm.cs` and diffs stay small.
- **Config ships twice:** `rules/*.json` is copied next to the exe (edit and press F5 to
  re-run), and also embedded in the exe as a fallback, so the single-file build still runs
  if it is copied somewhere on its own.
- **Charts show Warning+ anomalies by default.** Info-level flags (|z| > 3) are about 5% of
  minutes and would bury the chart; a checkbox shows them on demand.
- **Mouse-wheel zoom is off** on charts so the wheel scrolls the stacked chart panel; drag to
  pan, right-drag to zoom, click to autoscale still work.
- **The Predictions tab is fleet-wide** (soonest first) because that is the maintenance
  planning view; the per-engine projection is drawn on the Dashboard charts.
- **Extras that cost little:** a CSV path on the command line (or dropped on the exe or the
  window) opens at startup, and File › Re-run analysis (F5) re-reads the rules folder.

## Reporting

- **Export writes into a chosen folder** with fixed names, `engine-health-report.html` and
  `anomalies.csv`, matching the brief and keeping the pair together.
- **The HTML lists anomaly episodes, not raw anomalies.** A sensor sitting above its warning
  limit raises one alarm per minute; grouping Warning+ alarms less than 10 minutes apart
  turns thousands of rows into a short list of events. Every individual anomaly (including
  Info) is in `anomalies.csv`.
- **The report is fully self-contained:** inline CSS, no scripts, fonts or external links, and
  a print stylesheet so it can be saved as PDF from a browser.
- **`anomalies.csv` is written with a UTF-8 BOM** so Excel shows units such as °C correctly.

## Build and release

- **Single-file publish bundles native libraries** (`IncludeNativeLibrariesForSelfExtract`), so
  the brief's exact `dotnet publish` command gives one runnable exe. It is ~280 MB because it is
  uncompressed and ReadyToRun-compiled for low-end PCs (see "Low-resource tuning"); WinForms does
  not support trimming. The release zip compresses it back down for download.
- **A `win-x64` publish profile** mirrors that command for Visual Studio users.
- **Workflow actions are pinned to commit SHAs** (with the version in a comment), and the CI
  token is read-only. The release workflow is the only one with `contents: write`, and it
  creates the release with the GitHub CLI instead of a third-party action. It attaches the bare
  exe and a zip with the exe, the editable `rules/` folder and the sample logs.

## Review fixes

- **Fault episodes follow the log's own sampling interval** (median gap per engine, at least one
  minute). A run continues across gaps of up to two intervals, so 5-minute logs are scored
  correctly; the glitch tolerance is one interval.
- **Trends are not fitted when time and load move together** (1 − r²(time, load) < 0.05): the fit
  cannot tell degradation from a load ramp, so no trend is better than a wrong one.
- **Isolated spikes need at least 3 neighbours on each side**, so a spike in the first or last
  three samples of a log is never classed as a sensor glitch.
- **Rows with the wrong number of fields are rejected** with the line number, rather than read
  as empty values.
- **Limit files are validated:** a warning limit outside its critical limit is rejected.
- **`anomalies.csv` neutralises spreadsheet formulas** in text fields (a leading `=`, `+`, `-` or
  `@` gets a `'` prefix).
- **Detection runs one job per engine and sensor**, sharing the series between detectors, and
  engines are scored in parallel. On a 20-engine × 60-day log (1.7M readings) analysis went from
  about 5–6 s to 3.3–3.8 s and peak memory from about 1.1 GB to about 470 MB, with identical results.

## Low-resource tuning

Goal: run on a low-end PC (2 cores, 2–4 GB RAM, no GPU). Measured on the published exe with
`DOTNET_PROCESSOR_COUNT=2` and a 1 GB managed-heap limit to simulate one.

- **Readings are compact structs with float values** (about 48 bytes each instead of a ~120-byte
  object plus a reference). Sensors report 2–3 significant decimals, so float is ample; on the
  20-fleet evaluation every reported number is unchanged.
- **One copy of the data.** CSVs are read straight into per-engine lists, the analysis and UI share
  those lists, the previous log is released before the next one loads, and the generator streams
  straight to disk.
- **Charts are reused, not recreated.** The eight chart controls are built once and refilled for
  each engine, with float y-values, no anti-aliasing on the 1 px data line, info markers only when
  shown, and no rendering while the Dashboard tab is hidden or the window is minimised.
- **Runtime settings:** no single-file compression (assemblies are memory-mapped instead of
  unpacked into RAM: idle working set ~109 → ~55 MB), ReadyToRun (less JIT CPU), TieredPGO off,
  non-concurrent GC and `System.GC.ConserveMemory = 7`. The cost is a ~280 MB exe instead of ~97 MB.
- **Detection leaves one core free** for the UI (`MaxDegreeOfParallelism = cores − 1`).
- **Low-resource mode skips the ML.NET spike detector.** It is about three quarters of the
  analysis CPU (19.5 of ~26 CPU-seconds on 1.7M readings). On the 20-fleet evaluation it adds no
  detection the z-score and limit detectors don't already make, and it causes nearly all false
  alarms. It stays on by default because it is part of the brief; the app turns low-resource mode
  on automatically on machines with ≤ 2 cores or < 4 GB available memory, and it can be toggled
  from the File menu.
