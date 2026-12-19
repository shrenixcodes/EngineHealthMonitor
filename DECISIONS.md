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
