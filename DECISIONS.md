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
