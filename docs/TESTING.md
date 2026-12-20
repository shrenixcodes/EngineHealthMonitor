# Testing

This is the test report for Engine Health Monitor: what is tested, how to run it, what the
results were, and what is not covered. Design reasoning is in [DECISIONS.md](../DECISIONS.md),
the feature overview in [../README.md](../README.md), and performance numbers in
[BENCHMARKS.md](BENCHMARKS.md). Requirements are listed in [REQUIREMENTS.md](REQUIREMENTS.md).

## Summary

Last full run: 2026-12-20, Release configuration, .NET SDK 8.0.428, Windows 11, Intel i5-12450H
(12 logical cores), 7.7 GB RAM.

| Suite | Scope | Count | Result |
| --- | --- | --- | --- |
| Unit tests (xUnit 2.9.3) | `EngineHealth.Core`: CSV, generator, detectors, evaluation, rules, prediction, health score, reporting | 107 | 107 passed, 0 failed, 0 skipped (about 2 s test time, about 5 s with host start) |
| Continuous integration | GitHub Actions `ci.yml` on `windows-latest`: restore, build (warnings as errors), test, upload `.trx` | 1 workflow | Green on the latest `main` commit (`47b53d9`) |
| Accuracy evaluation | 20 seeds of the default fleet against generator ground truth | 100 engines, 80 faults, 300 glitches | Combined detection 100%, false-positive rate 0.0075%, rules correct on 80/80 faulty engines |
| Performance and stress | 1.7M-row file, low-end simulation | 2 scenarios | Pass (numbers in [BENCHMARKS.md](BENCHMARKS.md)) |
| Manual UI checks | WinForms app, run by hand with screenshots | 12 checks | 11 pass, 1 not run by hand (drag and drop) |

## How to run

```powershell
dotnet test                                      # all unit tests
dotnet test -c Release --logger trx              # also writes a .trx result file under TestResults/
dotnet test --filter "FullyQualifiedName~RuleEngineTests"   # one class
```

The tests need no display, no network and no files outside the repo. The test project copies
`rules/*.json` next to the test assembly, so the tests read the same limits and troubleshooting
rules that ship with the app.

CI runs the same restore, build, test sequence on every push to `main` and `develop` and on every
pull request, and uploads the `.trx` file as a build artifact.

## Unit tests

All unit tests are in `tests/EngineHealth.Core.Tests/`. They cover `EngineHealth.Core` only (see
[What is not tested](#what-is-not-tested)). Shared helpers (`TestData.cs`) build sensor series,
load the shipped rule files, and produce deterministic pseudo-noise from sine waves, so no test
depends on a random source. Generator tests use fixed seeds.

### Counts per class

| Class | Tests | Methods | Notes |
| --- | --- | --- | --- |
| `DetectorTests` | 20 | 16 | One theory with 5 cases |
| `EngineAnalyzerTests` | 3 | 3 | |
| `EngineLogTests` | 2 | 2 | |
| `EvaluationTests` | 7 | 7 | |
| `HealthScoreTests` | 15 | 9 | Two theories: 3 and 5 cases |
| `PredictionTests` | 10 | 10 | |
| `ReportingTests` | 9 | 9 | |
| `RuleEngineTests` | 18 | 13 | Two theories: 3 and 4 cases |
| `SensorCsvTests` | 13 | 13 | |
| `SyntheticDataGeneratorTests` | 10 | 10 | |
| **Total** | **107** | **92** | |

xUnit counts every `InlineData` or `MemberData` case of a theory as its own test, so the test
count is higher than the number of `[Fact]` and `[Theory]` methods. The Methods column is what you
get by counting methods in the source.

### DetectorTests

| Test | What it checks |
| --- | --- |
| `ZScore_FlagsOnlyTheSpike` | In an alternating 10/11 signal with one 20, only that sample is flagged, at the right minute, with z = 19 and Warning severity |
| `ZScore_SmallDeviation_IsInfoNotWarning` | A sample at z = 4.2 is Info: above the z > 3 flag level, below the z >= 6 Warning level |
| `ZScore_IgnoresReadingsBeforeWindowIsFull` | A wild first reading cannot be judged until the rolling window has filled, so nothing is raised |
| `ZScore_FlatSignal_DoesNotDivideByZero` | A constant signal has zero standard deviation and raises nothing |
| `MlNetSpike_FlagsLargeSpikeInNoise` | The ML.NET detector flags a 140 spike in noise around 85 as Warning |
| `StaticLimits_ClassifyHighAndLowBounds` | Coolant temperature and oil pressure map to none, Warning or Critical at the right values, for both high and low limits |
| `SensorLimits_ParseJsonWithComments` | The limits file accepts `//` comments; a sensor without limits gets the shared "no limits" value |
| `Merger_KeepsHighestSeverityAndNamesAllDetectors` | Two alarms on the same engine, sensor and minute become one record at the higher severity, named `Limits+ZScore`; a different sensor stays separate |
| `EachInjectedFault_IsDetectedAtWarningLevel` (5 cases) | For each of CoolantLeak, OilPumpWear, BearingWear, InjectorFault and SensorGlitch, a generated 3-day single-engine log is run through all three detectors and the evaluator reports exactly 1 episode and 1 detected |
| `ZScore_StuckHighMagnitudeSensor_RaisesNothing` | A constant 1500.7 rpm with one 0.01 blip raises nothing. This is a regression test for a rounding bug in the old running-sum implementation |
| `ZScore_ConstantRpm_RaisesNothing` | A constant 1500.1 rpm signal raises nothing |
| `Pipeline_RejectsDuplicateDetectorNames` | Two detectors with the same name are rejected, because merged records are keyed by name |
| `Merger_SeverityTie_KeepsAlphabeticallyFirstDetector` | When two detectors tie on severity, the same record wins whichever order they arrive in |
| `SensorLimits_WarningAboveCritical_NamesTheSensor` | A warning limit past the critical limit is rejected, and the error names the sensor |
| `SensorLimits_WarningLowBelowCritical_IsRejected` | The same check for low limits |
| `SensorLimits_UnknownSensor_BecomesInvalidDataException` | An unknown sensor name in the limits file becomes an `InvalidDataException` that wraps the JSON error |

### EngineAnalyzerTests

| Test | What it checks |
| --- | --- |
| `GroupedOverload_GivesSameResultAsFlat_AndWorksSingleThreaded` | Analysing pre-grouped engines, with parallelism forced to 1, gives the same anomalies and health scores as the flat-list overload |
| `DefaultParallelism_LeavesOneCoreFree` | The default degree of parallelism is the processor count minus one, never below 1 |
| `LowResourceMode_SkipsMlNetButStillDetectsFaults` | With ML.NET switched off, no ML.NET detector appears in the evaluation or in any anomaly, and the combined detection rate is still 100% on a 5-engine, 4-day fleet |

### EngineLogTests

| Test | What it checks |
| --- | --- |
| `GroupByEngine_SortsOnlyWhenNeededAndKeepsDuplicateOrder` | Grouping returns engines in ID order, sorts out-of-order rows by time, and keeps file order for duplicate timestamps |
| `ReadingValues_AreStoredAsFloat` | Sensor values round to float precision (within 1e-4) and readings keep value equality |

### EvaluationTests

| Test | What it checks |
| --- | --- |
| `FindsContiguousEpisodes` | A run of fault-labelled minutes becomes one episode with the correct start and end |
| `Detection_MeasuresTimeFromOnset` | Alarms at minutes 14 and 16 on an affected sensor give a detection rate of 1.0 and a time to detection of 4 minutes (first alarm minus onset) |
| `AlarmOnUnrelatedSensor_DoesNotCountAsDetection` | A vibration alarm during a coolant leak does not count |
| `FalsePositiveRate_CountsAlarmMinutesOnHealthyReadings` | Two alarms in the same healthy minute count once, Info does not count, an alarm during the fault does not count: 1 false minute out of 10 healthy gives 0.1 |
| `FiveMinuteSampling_FormsOneEpisode` | Episodes are built from the log's own sampling interval, so 5-minute data still forms a single episode |
| `AlarmsWithoutReadings_AreNotFalseAlarms` | Alarms with timestamps that have no reading (minute 500, minute -3) are ignored |
| `DuplicateRows_DoNotInflateNormalMinutes` | Doubling the log does not double the count of healthy minutes |

### HealthScoreTests

| Test | What it checks |
| --- | --- |
| `HealthyEngine_ScoresFullMarks` | A healthy engine with no anomalies scores 100, band Good |
| `ScoreNeverDropsBelowZero` | 5,000 Critical alarms with coolant past critical and oil pressure at 1.0 bar clamp to 0, band Poor |
| `ScoreStaysWithinBounds` (3 cases) | 0 Info, 10 Warning and 10,000 Critical alarms all give a score between 0 and 100 |
| `MoreSevereAnomalies_LowerTheScore` | 20 Critical alarms score lower than 20 Info alarms |
| `OldAnomalies_OutsideRecentWindow_AreIgnored` | A Critical alarm 3 days old does not affect the score (the window is 24 h) |
| `LimitPenalty_ScalesAcrossTheWarningBand` (5 cases) | Coolant 85, 95, 98.5, 102 and 130 give penalties 0, 20, 35, 50 and 50: zero when normal, 20 at the warning edge, linear to 50 at critical, capped beyond |
| `LimitPenalty_WorksForLowLimits` | The same scaling for oil pressure (4.5 gives 0, 2.5 gives 35, 1.0 gives 50) |
| `LimitPenalty_NoLimits_IsZero` | A sensor with no limits never costs health, whatever the value |
| `LimitPenalty_DegenerateBand_AtCriticalIsFullPenalty` | A limit with warning equal to or inside critical does not divide by zero and gives the full penalty at critical |

### PredictionTests

| Test | What it checks |
| --- | --- |
| `Trend_RecoversSlopeOfALinearSignal` | A clean 0.5 per hour ramp is fitted at slope 0.5 and R² 1.0, and the value at the window end is right |
| `Trend_LoadDrivenDailyCycle_IsNotMistakenForDegradation` | Coolant that follows a sine-wave load exactly gives load coefficient 0.13 and R² below 0.5, so a normal daily cycle is not read as wear |
| `Project_RisingTowardsHighLimit_ComputesHoursToCritical` | 92 rising at 0.5 per hour to a limit of 102 gives 20 h, the right estimated time, High confidence and a "~20 operating hours" summary |
| `Project_FallingTowardsLowLimit_ComputesHoursToCritical` | 3.5 bar falling at 0.05 per hour to a low limit of 2.0 gives 30 h |
| `Project_AlreadyPastLimit_IsZeroHours` | A value already beyond critical is reported as already critical, zero hours |
| `Project_TrendAwayFromTheOnlyLimit_HasNoPrediction` | A falling trend with only a high limit gives no prediction |
| `Predict_PoorFit_IsHidden` | Alternating noise with R² near 0 produces no prediction |
| `Predict_ClearDrift_IsReported` | A clean 0.4 per hour coolant drift gives exactly one prediction, on coolant, with the expected hours |
| `Trend_LoadRampingWithTime_CannotBeSeparated` | When load ramps in step with time, the fit cannot separate the two and returns no trend instead of a wrong one |
| `Summary_UsesInvariantCultureWhateverTheCurrentOne` | Under a German culture the summary still prints `102.5`, not `102,5` |

### ReportingTests

| Test | What it checks |
| --- | --- |
| `HtmlReport_IsSelfContainedAndCoversEverySection` | The report starts with a doctype, has inline CSS, contains no `<script>`, `<link>` or remote `src`, HTML-escapes the file name, includes the Fleet summary and Detector evaluation sections, and has an anchor for every engine |
| `AnomalyCsv_HasOneRowPerAnomaly` | The CSV header is exact and there is one data row per anomaly |
| `Episodes_GroupAlarmsThatAreCloseTogether` | Alarms 0, 1 and 5 minutes apart form one episode, an alarm an hour later forms a second, and an Info record is not an alarm; the episode keeps count, highest severity, peak value and end |
| `Episodes_PeakOfARampIsItsWorstValue` | For a rising ramp, the peak is the highest value |
| `Episodes_PeakForLowLimitIsTheLowestValue` | For oil pressure, the peak is the lowest value |
| `Episodes_StatisticalRunInsideTheBandFallsBackToFurthestFromMedian` | A statistical alarm that never crossed a limit reports the value furthest from the median |
| `HtmlReport_WithNoEngines_StillRenders` | An empty analysis gives a report with a "No engines in this log" message and the evaluation section, not an exception |
| `HtmlReport_UsesConfiguredRSquaredAndSluggedAnchors` | The report quotes the configured R² cut-off (0.65) instead of a hard-coded 0.5, and an engine called `Gen Set #1` gets a valid anchor id used consistently in the id and the link |
| `AnomalyCsv_NeutralisesFormulaInjection` | Values starting with `=` or `@` are prefixed with `'` so Excel does not run them as formulas |

### RuleEngineTests

| Test | What it checks |
| --- | --- |
| `Rule_MatchesOnlyWhenAllConditionsHold` | A two-condition rule does not fire on one condition and fires, with two pieces of evidence and its checks, when both hold |
| `Rule_IgnoresTrendWithPoorFit` | A falling oil-pressure trend with R² 0.3 does not satisfy "falling" |
| `AnySensorCondition_MatchesWhicheverSensorHasTheSpike` | A rule on sensor `any` fires for a spike on exhaust temperature and names that sensor in the evidence |
| `Diagnoses_AreOrderedBySeverity` | When two rules match, the Critical one is listed before the Info one |
| `InvalidRuleFile_IsRejectedWithAClearError` (3 cases) | An unknown sensor, an empty condition list and an unknown direction each raise `InvalidDataException` |
| `ShippedRuleFile_LoadsAtLeastTenRules` | `rules/troubleshooting.json` loads, every rule has at least one check, and rule IDs are unique |
| `GeneratedFault_IsDiagnosedByTheMatchingRule` (4 cases) | A generated CoolantLeak, OilPumpWear, BearingWear and InjectorFault is diagnosed as COOL-01, OIL-01, VIB-01 and INJ-01 respectively |
| `HealthyEngine_GetsNoEngineFaultDiagnosis` | A healthy generated engine has no diagnoses, no predictions and a health score of at least 90 |
| `IsolatedSpikeEvidence_ShowsTheMostRecentSpike` | With three isolated spikes, the evidence names the latest date and ends with "and 2 more" |
| `Evidence_FormatsNumbersInvariantlyUnderGermanCulture` | Evidence text prints `97.5` under a German culture |
| `Observation_CriticalOnlyLimitStillCountsAsAboveNormal` | A sensor with only a critical limit, and a value above it, counts as high and not normal |
| `Satisfies_NaNCurrentValueIsNeitherHighLowNorNormal` | A NaN reading matches none of high, low or normal |
| `Spike_InTheFirstSamplesIsNotJudgedIsolated` | A spike in the first samples, where there are no earlier neighbours to compare against, is not classed as an isolated glitch |

### SensorCsvTests

| Test | What it checks |
| --- | --- |
| `RoundTrip_PreservesReadingsWithinWrittenPrecision` | Write then read of a 2-engine fleet keeps the row count, timestamps, engine IDs, fault labels and values within the written precision (sampled every 97th row) |
| `RoundTrip_IsUnaffectedByCommaDecimalCulture` | Under a German culture the file has no `;` and values still parse back correctly |
| `Read_WithoutFaultLabelColumn_DefaultsToNone` | `FaultLabel` is optional and defaults to None |
| `Read_BadNumber_ReportsLineNumber` | `sixty` in the load column raises an error with line 3 and the column name |
| `Read_MissingColumn_IsReported` | A file with only three columns raises an error that names the first missing one |
| `Read_EmptyFile_Throws` | An empty file raises a `SensorLogFormatException` |
| `ShortRow_ReportsFieldCount` | A short row reports line 2 and "expected 11 fields but found 4" |
| `ConsecutiveRowsOfOneEngine_ShareTheIdString` | Consecutive rows of one engine reuse the same string instance (memory saving on large files) |
| `ReadByEngine_GroupsEnginesInIdOrderAndSortsOutOfOrderRows` | The grouped reader returns engines in ID order with rows sorted by time |
| `ReadByEngine_KeepsFileOrderForDuplicateTimestamps` | Rows with equal timestamps keep their file order |
| `ReadByEngine_BadNumber_ReportsLineNumber` | The grouped reader reports line numbers the same way |
| `ReadByEngine_MatchesFlatReadGroupedByEngine` | The grouped reader gives exactly the same result as reading flat and then grouping |
| `ReadByEngine_EmptyFile_Throws` | An empty file raises an error in the grouped reader too |

### SyntheticDataGeneratorTests

| Test | What it checks |
| --- | --- |
| `SameSeed_ProducesIdenticalOutput` | Two runs with the same seed give identical faults and readings |
| `DifferentSeed_ProducesDifferentOutput` | A different seed changes the readings |
| `Generates_OneReadingPerMinutePerEngine` | 5 engines x 4 days gives exactly 28,800 rows, spaced one minute apart per engine |
| `DefaultPlan_InjectsEveryFaultType` | The default plan labels every fault type, including None |
| `HigherLoad_RaisesExhaustTempAndFuelRate` | In healthy data, readings above 75% load average more than 50 degrees C hotter exhaust and 50 L/h more fuel than readings below 45% |
| `OilPumpWear_LowersOilPressureOverTime` | Oil pressure in the last hour is more than 1.5 bar below the pre-fault average |
| `ShortLog_PlannedOnsetsStayInsideTheLog` | In a 1-day log, planned degradation onsets are at least 6 h in, so the fault has time to develop |
| `ExplicitFaults_AreValidatedUpFront` | Six bad requests are each rejected with a specific message: two degradations on one engine, a glitch without a sensor, an onset off a whole minute, before the log, after the log, and an unknown engine |
| `Stream_WritesSameCsvAsGenerate` | The streaming generator (used for very large files) writes byte-identical CSV to the in-memory one, with the same fault list |
| `Stream_CanBeEnumeratedTwice` | A stream can be enumerated twice with the same results |

## System-level accuracy evaluation

Unit tests show each piece behaves. They do not show that the whole detector set finds faults. For
that, the generator's ground-truth labels are used: a script runs the same Core code as the app's
Evaluation tab over 20 seeds of the default fleet (5 engines x 14 days each, so 100 engines,
80 faults and 300 sensor glitches) and scores each detector.

How a result is counted:

- **Detected:** a Warning or Critical alarm on a sensor the fault affects, while the fault is
  active. Info alarms do not count.
- **Time to detection:** time from fault onset to the first such alarm, averaged over the episodes.
- **False-positive rate:** the share of healthy engine-minutes that have a Warning or Critical
  alarm. Several alarms in one minute count once.
- The detectors never read `FaultLabel`. Only the scoring does.

| Detector | CoolantLeak | OilPumpWear | BearingWear | InjectorFault | SensorGlitch | Overall | False-positive rate |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Rolling z-score | 0/20 | 0/20 | 20/20 (7.3 h) | 20/20 (0.9 h) | 300/300 (0 min) | 89.5% | 0.0002% |
| ML.NET spike | 0/20 | 1/20 (19.4 h) | 20/20 (6.3 h) | 20/20 (0.9 h) | 300/300 (0 min) | 89.7% | 0.0075% |
| Static limits | 20/20 (21.4 h) | 20/20 (27.8 h) | 20/20 (17.2 h) | 20/20 (7.4 h) | 130/300 (0 min) | 55.3% | 0% |
| Combined | 20/20 (21.4 h) | 20/20 (27.4 h) | 20/20 (6.3 h) | 20/20 (0.9 h) | 300/300 (0 min) | 100% | 0.0075% |

Cells show detected / episodes and, in brackets, the mean time to detection.

What this shows:

- The statistical detectors find sudden events within minutes but cannot see slow drift. Coolant
  leak and oil pump wear are only caught by the static limits, about a day after onset. This is the
  gap the trend predictor is for.
- The detectors complement each other: the combined set reaches 100% where no single one does.
- The troubleshooting rules gave the correct diagnosis on **80 of 80** faulty engines.
- **Healthy reference engines:** 19 of 20 were clean (health 80 or above, no predictions). In seed 5,
  GEN-01 had weak drifts (R² 0.54 and 0.58) that triggered a false COOL-01 diagnosis and two
  low-confidence predictions more than 290 h out. Its health score stayed at 95. This is a known
  limitation of the R² >= 0.5 cut-off, described in [DECISIONS.md](../DECISIONS.md) and the
  [README](../README.md).

The 100% result is on synthetic data from the same generator that the thresholds were tuned on. It
is a regression check and a demonstration, not a field accuracy claim.

## Performance and stress tests

Full numbers, method and tuning reasoning are in [BENCHMARKS.md](BENCHMARKS.md). The scenarios:

| Scenario | What it shows | Result |
| --- | --- | --- |
| Large file: 20 engines x 60 days, 1,728,000 readings (138 MB CSV) | Loads and analyses without running out of memory. Run repeatedly, results are identical: 108,692 anomalies, 54 diagnoses, 29 predictions | Pass |
| Low-end simulation: `DOTNET_PROCESSOR_COUNT=2` and `DOTNET_GCHeapHardLimit=0x40000000` (1 GB heap) on the published exe | App switches to low-resource mode by itself and still completes the 1.7M-row file | Pass |

The repeat-run check doubles as a determinism test for the parallel analysis: the same input must
give the same output however the work is scheduled. `GroupedOverload_GivesSameResultAsFlat_AndWorksSingleThreaded`
checks a smaller version of this in the unit suite.

## Manual UI checks

The WinForms layer has no automated tests. These checks were done by launching the app and
looking at the result. Where a check was recorded, the Evidence column links the GIF or screenshot
in `docs/screenshots/`.

| Check | Result | Evidence |
| --- | --- | --- |
| Dashboard shows one chart per sensor with anomaly markers, limit lines and the dashed trend projection | Pass | [dashboard.gif](screenshots/dashboard.gif) |
| Troubleshooting tab lists the diagnosis, evidence and ordered checks | Pass | [troubleshooting.gif](screenshots/troubleshooting.gif) |
| Predictions tab shows hours to critical with confidence | Pass | [predictions.png](screenshots/predictions.png) |
| Evaluation tab shows the per-detector table | Pass | [evaluation.png](screenshots/evaluation.png) |
| Generate-data dialog creates a fleet and loads it | Pass | [demo.gif](screenshots/demo.gif) |
| A bad CSV shows an error dialog that names the line number | Pass | |
| The info-marker toggle shows and hides Info-level anomalies | Pass | [dashboard.gif](screenshots/dashboard.gif) |
| Low-resource mode shows its status text and skips the ML.NET row | Pass | [low-resource-mode.gif](screenshots/low-resource-mode.gif) |
| The published single-file exe runs on its own using its embedded rules | Pass | |
| Drag and drop of a CSV file onto the window opens it | Not run by hand. The drop handler calls the same load method as File > Open, which was checked | |
| HTML report export opens and is self-contained | Pass | |
| `anomalies.csv` export opens with the expected columns | Pass | |

## What is not tested

- **The WinForms UI has no automated tests.** Everything in `EngineHealth.App` (forms, chart
  drawing, dialogs, drag and drop, menus) is checked by hand only, as above. A regression there
  would not fail CI.
- **Synthetic data only.** All tests and the accuracy figures use data from the project's own
  generator. There is no field data from real engines, so the figures say the detectors work on
  this model of a genset, not on real ones. Sensor dropouts, ambient changes, maintenance resets
  and multiple simultaneous faults are not modelled.
- **Thresholds were tuned on the same generator.** Z-score levels, the R² cut-off and rule windows
  were chosen while looking at this data, so the 100% combined result is optimistic.
- **One known false positive** remains (seed 5, described above) and is not covered by a test that
  asserts it is fixed.
- **Performance is measured, not asserted.** The benchmarks are manual runs on one machine. No
  unit test fails if the app becomes slower or uses more memory.
- **Windows only.** CI runs on `windows-latest`. Core targets plain `net8.0` and should run
  elsewhere, but that has not been tried.
- **No coverage report** is produced, so the unit test list above is the evidence of scope rather
  than a line-coverage percentage.
