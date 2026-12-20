# Requirements and traceability

What Engine Health Monitor is required to do, where each requirement is implemented, and how it
is checked. For the overview see [../README.md](../README.md); for the reasoning behind open
choices see [../DECISIONS.md](../DECISIONS.md); for the test suite and measurement method see
[TESTING.md](TESTING.md) and [BENCHMARKS.md](BENCHMARKS.md).

Paths are relative to the repository root. Test names are in `tests/EngineHealth.Core.Tests/`.

**Verification methods**

- **Unit test:** an xUnit test in the named class. 107 tests, all passing in about 2 s.
- **20-seed evaluation:** the Core code run over 20 seeds of the default fleet (100 engines, 80
  faults, 300 sensor glitches), as reported in the README.
- **Manual UI check:** done by hand in the running app. The WinForms layer has no automated tests.

**Status:** *Met*, or *Met with limitation* where the requirement is satisfied but a caveat applies.
The caveat is given in the row.

## 1. Functional requirements

### 1.1 Data input

| ID | Requirement | Implemented in | Verified by | Status |
| --- | --- | --- | --- | --- |
| FR-01 | The app loads a minute-by-minute engine log from CSV with the columns Timestamp, EngineId, Rpm, LoadPercent, CoolantTempC, OilPressureBar, OilTempC, ExhaustGasTempC, VibrationMmS, FuelRateLph and an optional FaultLabel. | `src/EngineHealth.Core/Data/SensorCsv.cs` | `SensorCsvTests.RoundTrip_PreservesReadingsWithinWrittenPrecision`, `SensorCsvTests.RoundTrip_IsUnaffectedByCommaDecimalCulture`, `SensorCsvTests.Read_WithoutFaultLabelColumn_DefaultsToNone` | Met |
| FR-02 | Rows are grouped per engine and sorted by time, and out-of-order or duplicate-timestamp rows do not change the result. | `SensorCsv.ReadByEngine`, `src/EngineHealth.Core/Models/EngineLog.cs` | `SensorCsvTests.ReadByEngine_GroupsEnginesInIdOrderAndSortsOutOfOrderRows`, `SensorCsvTests.ReadByEngine_KeepsFileOrderForDuplicateTimestamps`, `SensorCsvTests.ReadByEngine_MatchesFlatReadGroupedByEngine`, `EngineLogTests.GroupByEngine_SortsOnlyWhenNeededAndKeepsDuplicateOrder` | Met |
| FR-03 | A malformed CSV is rejected with an error that names the line number (bad number, wrong field count, missing column, empty file). | `SensorLogFormatException` in `src/EngineHealth.Core/Data/SensorCsv.cs` | `SensorCsvTests.Read_BadNumber_ReportsLineNumber`, `SensorCsvTests.ShortRow_ReportsFieldCount`, `SensorCsvTests.Read_MissingColumn_IsReported`, `SensorCsvTests.Read_EmptyFile_Throws`, `SensorCsvTests.ReadByEngine_BadNumber_ReportsLineNumber`, `SensorCsvTests.ReadByEngine_EmptyFile_Throws` | Met |
| FR-04 | Detection never reads FaultLabel, so a log without labels still loads and is analysed. | `SensorCsv.cs`, `src/EngineHealth.Core/Detection/` | `SensorCsvTests.Read_WithoutFaultLabelColumn_DefaultsToNone`; code inspection (detectors take sensor series only) | Met |

### 1.2 Synthetic data

| ID | Requirement | Implemented in | Verified by | Status |
| --- | --- | --- | --- | --- |
| FR-05 | The generator produces one reading per minute per engine, and the same seed gives identical output. | `src/EngineHealth.Core/Data/SyntheticDataGenerator.cs` | `SyntheticDataGeneratorTests.SameSeed_ProducesIdenticalOutput`, `SyntheticDataGeneratorTests.DifferentSeed_ProducesDifferentOutput`, `SyntheticDataGeneratorTests.Generates_OneReadingPerMinutePerEngine` | Met |
| FR-06 | The default fleet injects every fault type (CoolantLeak, OilPumpWear, BearingWear, InjectorFault, SensorGlitch) and writes each as a FaultLabel ground truth per minute. | `SyntheticDataGenerator.cs`, `src/EngineHealth.Core/Models/SensorReading.cs` | `SyntheticDataGeneratorTests.DefaultPlan_InjectsEveryFaultType`, `SyntheticDataGeneratorTests.ShortLog_PlannedOnsetsStayInsideTheLog`, `SyntheticDataGeneratorTests.ExplicitFaults_AreValidatedUpFront` | Met |
| FR-07 | Generated data follows the physics the rules rely on: higher load raises EGT and fuel rate, and oil pump wear lowers oil pressure over time. | `SyntheticDataGenerator.cs` | `SyntheticDataGeneratorTests.HigherLoad_RaisesExhaustTempAndFuelRate`, `SyntheticDataGeneratorTests.OilPumpWear_LowersOilPressureOverTime` | Met |
| FR-08 | The generator can stream straight to a CSV file, and the streamed output matches the in-memory output. | `SyntheticDataGenerator.cs` (stream overloads), `src/EngineHealth.App/Ui/GenerateDataDialog.cs` | `SyntheticDataGeneratorTests.Stream_WritesSameCsvAsGenerate`, `SyntheticDataGeneratorTests.Stream_CanBeEnumeratedTwice`; Manual UI check (File > Generate sample data) | Met |

### 1.3 Anomaly detection

| ID | Requirement | Implemented in | Verified by | Status |
| --- | --- | --- | --- | --- |
| FR-09 | A rolling z-score detector flags readings more than 3 standard deviations from the previous 60 readings as Info and 6 or more as Warning, and does nothing until the window is full. | `src/EngineHealth.Core/Detection/RollingZScoreDetector.cs` | `DetectorTests.ZScore_FlagsOnlyTheSpike`, `DetectorTests.ZScore_SmallDeviation_IsInfoNotWarning`, `DetectorTests.ZScore_IgnoresReadingsBeforeWindowIsFull` | Met |
| FR-10 | The z-score detector copes with flat or high-magnitude constant signals without dividing by zero or raising false alarms. | `RollingZScoreDetector.cs`, `src/EngineHealth.Core/Analysis/Statistics.cs` | `DetectorTests.ZScore_FlatSignal_DoesNotDivideByZero`, `DetectorTests.ZScore_StuckHighMagnitudeSensor_RaisesNothing`, `DetectorTests.ZScore_ConstantRpm_RaisesNothing` | Met |
| FR-11 | An ML.NET IID spike detector flags large spikes in a noisy series. | `src/EngineHealth.Core/Detection/MlNetSpikeDetector.cs` | `DetectorTests.MlNetSpike_FlagsLargeSpikeInNoise` | Met |
| FR-12 | A static-limit detector raises Warning and Critical for values beyond the high and low bounds in `rules/sensor-limits.json`. | `src/EngineHealth.Core/Detection/StaticLimitDetector.cs`, `src/EngineHealth.Core/Configuration/SensorLimits.cs` | `DetectorTests.StaticLimits_ClassifyHighAndLowBounds`, `DetectorTests.SensorLimits_ParseJsonWithComments` | Met |
| FR-13 | Invalid limit files are rejected with a clear error (warning beyond critical, unknown sensor). | `SensorLimits.cs` | `DetectorTests.SensorLimits_WarningAboveCritical_NamesTheSensor`, `DetectorTests.SensorLimits_WarningLowBelowCritical_IsRejected`, `DetectorTests.SensorLimits_UnknownSensor_BecomesInvalidDataException` | Met |
| FR-14 | Anomalies on the same engine, sensor and minute are merged into one record that keeps the highest severity and names every detector that fired. | `src/EngineHealth.Core/Detection/AnomalyMerger.cs` | `DetectorTests.Merger_KeepsHighestSeverityAndNamesAllDetectors`, `DetectorTests.Merger_SeverityTie_KeepsAlphabeticallyFirstDetector` | Met |
| FR-15 | Detectors share one interface and run through a pipeline that rejects duplicate detector names. | `src/EngineHealth.Core/Detection/IAnomalyDetector.cs`, `DetectionPipeline.cs` | `DetectorTests.Pipeline_RejectsDuplicateDetectorNames` | Met |
| FR-16 | Each injected fault type is detected at Warning level on the combined detectors. | `DetectionPipeline.cs`, `EngineAnalyzer.cs` | `DetectorTests.EachInjectedFault_IsDetectedAtWarningLevel` (theory over `FaultType`); 20-seed evaluation (100% combined) | Met |
| FR-17 | Detection is limited to six health channels. Rpm and load are operating conditions and never raise alarms. | `src/EngineHealth.Core/Models/Sensor.cs`, `EngineAnalyzer.cs` | `DetectorTests.ZScore_ConstantRpm_RaisesNothing`; code inspection | Met |

### 1.4 Health score

| ID | Requirement | Implemented in | Verified by | Status |
| --- | --- | --- | --- | --- |
| FR-18 | Each engine gets a health score from 0 to 100, and a healthy engine scores 100. | `src/EngineHealth.Core/Health/HealthScoreCalculator.cs` | `HealthScoreTests.HealthyEngine_ScoresFullMarks`, `HealthScoreTests.ScoreNeverDropsBelowZero`, `HealthScoreTests.ScoreStaysWithinBounds` | Met |
| FR-19 | The score falls with more and more severe recent anomalies and ignores anomalies older than 24 h. | `HealthScoreCalculator.cs` | `HealthScoreTests.MoreSevereAnomalies_LowerTheScore`, `HealthScoreTests.OldAnomalies_OutsideRecentWindow_AreIgnored` | Met |
| FR-20 | The score falls as the current value moves across the warning band towards the critical limit, for high and low limits alike. | `HealthScoreCalculator.cs` | `HealthScoreTests.LimitPenalty_ScalesAcrossTheWarningBand`, `HealthScoreTests.LimitPenalty_WorksForLowLimits`, `HealthScoreTests.LimitPenalty_NoLimits_IsZero`, `HealthScoreTests.LimitPenalty_DegenerateBand_AtCriticalIsFullPenalty` | Met |
| FR-21 | The score is shown green from 80, amber from 50 to 79 and red below 50. | `HealthScoreCalculator.cs` (`GoodFrom`, `DegradedFrom`), `src/EngineHealth.App/Ui/EngineListBox.cs`, `Theme.cs` | Manual UI check; 20-seed evaluation for the score inputs | Met |
| FR-22 | A reliable time-to-critical prediction lowers the score by up to 30 points, fading to zero at 168 h. | `HealthScoreCalculator.cs`, `src/EngineHealth.Core/Analysis/EngineAnalyzer.cs` | Indirect: `HealthScoreTests.*`, `PredictionTests.Predict_ClearDrift_IsReported`; the trend term has no dedicated unit test | Met with limitation |

### 1.5 Troubleshooting

| ID | Requirement | Implemented in | Verified by | Status |
| --- | --- | --- | --- | --- |
| FR-23 | Troubleshooting rules are loaded from an editable JSON file, and the shipped file contains at least 10 rules. | `src/EngineHealth.Core/Rules/RuleEngine.cs`, `TroubleshootingRule.cs`, `rules/troubleshooting.json` | `RuleEngineTests.ShippedRuleFile_LoadsAtLeastTenRules` | Met |
| FR-24 | A rule matches only when all of its conditions hold, and conditions on a trend with a poor fit do not match. | `RuleEngine.cs`, `src/EngineHealth.Core/Rules/SensorObservation.cs` | `RuleEngineTests.Rule_MatchesOnlyWhenAllConditionsHold`, `RuleEngineTests.Rule_IgnoresTrendWithPoorFit` | Met |
| FR-25 | A condition on `any` sensor matches whichever sensor satisfies it. | `RuleEngine.cs` | `RuleEngineTests.AnySensorCondition_MatchesWhicheverSensorHasTheSpike` | Met |
| FR-26 | Each diagnosis shows the likely cause, the evidence and an ordered list of checks, and diagnoses are ordered by severity. | `RuleEngine.cs`, `TroubleshootingRule.cs`, `src/EngineHealth.App/MainForm.cs` | `RuleEngineTests.Diagnoses_AreOrderedBySeverity`; Manual UI check (Troubleshooting tab) | Met |
| FR-27 | A malformed rules file is rejected with a clear error. | `RuleEngine.cs` | `RuleEngineTests.InvalidRuleFile_IsRejectedWithAClearError` | Met |
| FR-28 | Each generated fault type is diagnosed by its matching rule, and a healthy engine gets no engine-fault diagnosis. | `RuleEngine.cs`, `rules/troubleshooting.json` | `RuleEngineTests.GeneratedFault_IsDiagnosedByTheMatchingRule`, `RuleEngineTests.HealthyEngine_GetsNoEngineFaultDiagnosis`; 20-seed evaluation (80/80 correct) | Met with limitation. One healthy engine of 20 (seed 5) triggered a false COOL-01. |
| FR-29 | An isolated sensor glitch is told apart from repeating spikes, and a spike in the first or last samples is never judged isolated. | `RuleEngine.cs`, `SensorObservation.cs` | `RuleEngineTests.IsolatedSpikeEvidence_ShowsTheMostRecentSpike`, `RuleEngineTests.Spike_InTheFirstSamplesIsNotJudgedIsolated`, `RuleEngineTests.Satisfies_NaNCurrentValueIsNeitherHighLowNorNormal`, `RuleEngineTests.Observation_CriticalOnlyLimitStillCountsAsAboveNormal` | Met |
| FR-30 | Evidence text formats numbers with the invariant culture whatever the machine locale. | `RuleEngine.cs`, `src/EngineHealth.Core/Prediction/MaintenancePredictor.cs` | `RuleEngineTests.Evidence_FormatsNumbersInvariantlyUnderGermanCulture`, `PredictionTests.Summary_UsesInvariantCultureWhateverTheCurrentOne` | Met |
| FR-31 | Pressing F5 re-reads the rules folder and re-runs the analysis without restarting or recompiling. | `src/EngineHealth.App/MainForm.cs` (Re-run analysis, F5), `src/EngineHealth.App/Ui/ConfigFiles.cs` | Manual UI check (edit `rules/troubleshooting.json`, press F5) | Met |
| FR-32 | If the rules folder is missing, the app falls back to the rule files embedded in the exe. | `ConfigFiles.cs`, `EngineHealth.App.csproj` | Manual UI check (exe run on its own, without `rules/`) | Met |

### 1.6 Predictive maintenance

| ID | Requirement | Implemented in | Verified by | Status |
| --- | --- | --- | --- | --- |
| FR-33 | A linear trend with a load term is fitted per sensor over the last 24 h, and it recovers the slope of a known linear signal. | `src/EngineHealth.Core/Analysis/TrendAnalyzer.cs` | `PredictionTests.Trend_RecoversSlopeOfALinearSignal` | Met |
| FR-34 | The normal daily load cycle is not mistaken for degradation, and a trend that cannot be separated from a load ramp is not fitted. | `TrendAnalyzer.cs` | `PredictionTests.Trend_LoadDrivenDailyCycle_IsNotMistakenForDegradation`, `PredictionTests.Trend_LoadRampingWithTime_CannotBeSeparated` | Met |
| FR-35 | Hours to critical is computed for a rising trend towards a high limit and a falling trend towards a low limit, and is 0 when the limit is already passed. | `src/EngineHealth.Core/Prediction/MaintenancePredictor.cs` | `PredictionTests.Project_RisingTowardsHighLimit_ComputesHoursToCritical`, `PredictionTests.Project_FallingTowardsLowLimit_ComputesHoursToCritical`, `PredictionTests.Project_AlreadyPastLimit_IsZeroHours` | Met |
| FR-36 | No prediction is made when the trend heads away from the only limit. | `MaintenancePredictor.cs` | `PredictionTests.Project_TrendAwayFromTheOnlyLimit_HasNoPrediction` | Met |
| FR-37 | Each prediction carries an R-squared value, and fits with R-squared under 0.5 are hidden. | `MaintenancePredictor.cs` | `PredictionTests.Predict_PoorFit_IsHidden`, `PredictionTests.Predict_ClearDrift_IsReported` | Met |
| FR-38 | Crossings more than 30 days out are hidden, and confidence is High at R-squared 0.8 or above and Medium otherwise. | `MaintenancePredictor.cs` | Code inspection and `ReportingTests.HtmlReport_UsesConfiguredRSquaredAndSluggedAnchors`; no dedicated test for the 30-day cut-off | Met with limitation |
| FR-39 | The projection is drawn as a dashed line on the sensor chart, and the Predictions tab lists the fleet soonest first. | `src/EngineHealth.App/Ui/SensorChartFactory.cs` (`LinePattern.Dashed`), `MainForm.cs` | Manual UI check (Dashboard and Predictions tabs) | Met |

### 1.7 Evaluation

| ID | Requirement | Implemented in | Verified by | Status |
| --- | --- | --- | --- | --- |
| FR-40 | Ground-truth labels are grouped into contiguous fault episodes, and the grouping follows the log's own sampling interval (a 5-minute log gives one episode). | `src/EngineHealth.Core/Evaluation/DetectorEvaluator.cs` | `EvaluationTests.FindsContiguousEpisodes`, `EvaluationTests.FiveMinuteSampling_FormsOneEpisode` | Met |
| FR-41 | An episode counts as detected only by a Warning or Critical alarm on a sensor that fault affects, and the time to detection is measured from onset. | `DetectorEvaluator.cs` | `EvaluationTests.Detection_MeasuresTimeFromOnset`, `EvaluationTests.AlarmOnUnrelatedSensor_DoesNotCountAsDetection` | Met |
| FR-42 | The false-positive rate is the share of healthy engine-minutes with an alarm, ignoring alarms with no reading and duplicate rows. | `DetectorEvaluator.cs` | `EvaluationTests.FalsePositiveRate_CountsAlarmMinutesOnHealthyReadings`, `EvaluationTests.AlarmsWithoutReadings_AreNotFalseAlarms`, `EvaluationTests.DuplicateRows_DoNotInflateNormalMinutes` | Met |
| FR-43 | The Evaluation tab shows per-detector, per-fault detection rate, false-positive rate and mean time to detection, and says so when the log has no labels. | `DetectorEvaluator.cs`, `MainForm.cs` | 20-seed evaluation (README table); Manual UI check (Evaluation tab) | Met |
| FR-44 | Over 20 seeds of the default fleet, the combined detectors detect every fault and glitch. | `EngineAnalyzer.cs`, `DetectorEvaluator.cs` | 20-seed evaluation: 100% combined detection, false-positive rate 0.0075%, correct rule diagnosis 80 of 80 | Met with limitation. Slow drifts are caught only at a limit crossing, about a day after onset. |

### 1.8 Reporting

| ID | Requirement | Implemented in | Verified by | Status |
| --- | --- | --- | --- | --- |
| FR-45 | The app exports a self-contained HTML report (no scripts or external links) covering fleet summary, diagnoses, predictions, anomaly episodes and evaluation. | `src/EngineHealth.Core/Reporting/HtmlReportWriter.cs` | `ReportingTests.HtmlReport_IsSelfContainedAndCoversEverySection`, `ReportingTests.HtmlReport_WithNoEngines_StillRenders`, `ReportingTests.HtmlReport_UsesConfiguredRSquaredAndSluggedAnchors` | Met |
| FR-46 | The app exports `anomalies.csv` with one row per anomaly, and text fields starting with `=`, `+`, `-` or `@` are neutralised. | `src/EngineHealth.Core/Reporting/AnomalyCsvWriter.cs` | `ReportingTests.AnomalyCsv_HasOneRowPerAnomaly`, `ReportingTests.AnomalyCsv_NeutralisesFormulaInjection` | Met |
| FR-47 | The HTML report lists anomaly episodes (Warning+ alarms less than 10 minutes apart grouped) with the worst value as the peak. | `src/EngineHealth.Core/Reporting/AnomalyEpisodes.cs` | `ReportingTests.Episodes_GroupAlarmsThatAreCloseTogether`, `ReportingTests.Episodes_PeakOfARampIsItsWorstValue`, `ReportingTests.Episodes_PeakForLowLimitIsTheLowestValue`, `ReportingTests.Episodes_StatisticalRunInsideTheBandFallsBackToFurthestFromMedian` | Met |
| FR-48 | Export (Ctrl+E) writes both files into a folder the user chooses and offers to open the report. | `MainForm.cs` (`ExportReportAsync`) | Manual UI check | Met |

### 1.9 User interface

| ID | Requirement | Implemented in | Verified by | Status |
| --- | --- | --- | --- | --- |
| FR-49 | The dashboard shows one ScottPlot chart per sensor with anomaly markers, warning and critical limit lines, and the dashed trend projection. | `src/EngineHealth.App/Ui/SensorChartFactory.cs`, `MainForm.cs` | Manual UI check | Met |
| FR-50 | Charts show Warning and above by default, and a checkbox adds Info-level markers. | `MainForm.cs`, `SensorChartFactory.cs` | Manual UI check | Met |
| FR-51 | An engine list shows each engine with its colour-coded health score, and selecting one refills the charts. | `src/EngineHealth.App/Ui/EngineListBox.cs`, `Theme.cs`, `MainForm.cs` | Manual UI check | Met |
| FR-52 | Loading and analysis run on a background thread with a progress bar, so the window stays responsive. | `MainForm.cs` (`Progress<AnalysisProgress>`, async handlers), `EngineAnalyzer.cs` | Manual UI check; `EngineAnalyzerTests.GroupedOverload_GivesSameResultAsFlat_AndWorksSingleThreaded` for the analyser itself | Met |
| FR-53 | A bad CSV shows an error dialog with the line number, and unexpected errors show a dialog instead of crashing. | `MainForm.cs` (`SensorLogFormatException` handler), `src/EngineHealth.App/Program.cs` | `SensorCsvTests.Read_BadNumber_ReportsLineNumber` for the message; Manual UI check for the dialog | Met |
| FR-54 | A CSV can be opened from File > Open, dropped on the window or exe, or passed on the command line. | `MainForm.cs` (`AllowDrop`, `DragDrop`), `Program.cs` | Manual UI check (File > Open, command line); the drop handler by code inspection, as it calls the same load method | Met |
| FR-55 | A low-resource mode, toggled from the File menu, skips the ML.NET detector and re-runs the analysis. | `MainForm.cs` (`_lowResourceItem`), `EngineAnalyzer.cs` | `EngineAnalyzerTests.LowResourceMode_SkipsMlNetButStillDetectsFaults`; Manual UI check for the toggle | Met |
| FR-56 | Low-resource mode turns on automatically on machines with 2 or fewer logical cores or less than 4 GB of available memory. | `EngineAnalyzer.cs` (line 30 default), `MainForm.cs` | Simulated low-end run (`DOTNET_PROCESSOR_COUNT=2`, 1 GB heap limit); see [BENCHMARKS.md](BENCHMARKS.md) | Met |

## 2. Non-functional requirements

All measurements were taken on one machine: Windows 11, Intel i5-12450H (12 logical cores), 7.7 GB
RAM, .NET 8.0.428. "Core benchmark" means the Core library on a generated 20-engine, 60-day log
(1,728,000 readings, 138 MB CSV). "Published exe" means the self-contained win-x64 build. Details
are in [BENCHMARKS.md](BENCHMARKS.md).

### 2.1 Performance

| ID | Requirement and target | Measured result | How measured | Status |
| --- | --- | --- | --- | --- |
| NFR-01 | Load a 1.7M-reading, 138 MB CSV in under 5 s. | 2.0 to 3.4 s | Core benchmark | Met |
| NFR-02 | Run the full analysis of 1.7M readings in under 10 s on a 12-core machine. | 4.5 to 7.3 s | Core benchmark | Met |
| NFR-03 | The UI stays responsive during load and analysis, which run off the UI thread, and the analysis leaves one core free. | Analysis uses `cores - 1` workers; no UI freeze seen | `EngineAnalyzerTests.DefaultParallelism_LeavesOneCoreFree`; Manual UI check | Met |
| NFR-04 | The unit test suite finishes in under 10 s. | 107 tests in about 2 s | `dotnet test` locally and on CI | Met |

### 2.2 Resource usage (RAM and CPU)

| ID | Requirement and target | Measured result | How measured | Status |
| --- | --- | --- | --- | --- |
| NFR-05 | Peak working set for the 1.7M-reading analysis under 500 MB in the Core library. | 334 to 348 MB (about 1.1 GB before optimisation) | Core benchmark | Met |
| NFR-06 | Published exe idle under 100 MB. | 67 MB (111 MB before tuning) | Peak RAM of the exe with no file open | Met |
| NFR-07 | Published exe, 7-day sample (50k readings), under 150 MB. | 125 MB and 1.8 s CPU (174 MB and 2.7 s before) | Peak RAM and total CPU time of the exe | Met |
| NFR-08 | Published exe, 1.7M readings, under 500 MB. | 368 MB and 24.0 s CPU (517 MB and 30.2 s before) | Peak RAM and total CPU time of the exe | Met |
| NFR-09 | The ML.NET detector is the dominant CPU cost and is documented. On the 1.7M-reading file the detectors cost as follows. | z-score 0.42 s wall / 1.0 s CPU; ML.NET spike 4.75 s wall / 36 s CPU; static limits 0.36 s wall / 3.4 s CPU | Per-detector timing on the Core benchmark | Met |

### 2.3 Low-end hardware support

| ID | Requirement and target | Measured result | How measured | Status |
| --- | --- | --- | --- | --- |
| NFR-10 | On a simulated low-end PC (2 cores, 1 GB heap limit), the 1.7M-reading log stays under 500 MB and finishes in under 10 s of CPU. | 372 MB, 5.0 s CPU, settled in 5.3 s | Published exe with `DOTNET_PROCESSOR_COUNT=2` and a 1 GB heap limit, low-resource mode on automatically | Met |
| NFR-11 | On the same simulated machine, idle and the 7-day sample stay under 150 MB. | Idle 66 MB and 0.3 s CPU; 7-day sample 107 MB and 0.9 s CPU | Same setup | Met |
| NFR-12 | Low-resource mode turns on by itself when `ProcessorCount <= 2` or available memory is under 4 GB, and can be switched from the File menu. | Verified in the simulated low-end runs | Simulated low-end runs; `EngineAnalyzerTests.LowResourceMode_SkipsMlNetButStillDetectsFaults` | Met |
| NFR-13 | Low-resource mode keeps detection quality for the shipped fleet. | Z-score and limits alone detect every fault and glitch on the 20-seed fleet with fewer false alarms. The ML.NET row of the Evaluation tab is lost. | 20-seed evaluation; `EngineAnalyzerTests.LowResourceMode_SkipsMlNetButStillDetectsFaults` | Met with limitation |
| NFR-14 | Readings use a compact float-based struct, and one copy of the data is shared by analysis and UI. | About 48 bytes per reading instead of about 120 | `EngineLogTests.ReadingValues_AreStoredAsFloat`; see [DECISIONS.md](../DECISIONS.md#low-resource-tuning) | Met |

### 2.4 Accuracy

| ID | Requirement and target | Measured result | How measured | Status |
| --- | --- | --- | --- | --- |
| NFR-15 | Combined detection rate of at least 95% of injected faults and glitches. | 100% (80 of 80 faults, 300 of 300 glitches) | 20-seed evaluation, 100 engines | Met |
| NFR-16 | False-positive rate under 0.05% of healthy engine-minutes. | 0.0075% | 20-seed evaluation | Met |
| NFR-17 | Correct rule diagnosis on at least 95% of faulty engines. | 80 of 80 | 20-seed evaluation; `RuleEngineTests.GeneratedFault_IsDiagnosedByTheMatchingRule` | Met |
| NFR-18 | Healthy reference engines produce no engine-fault diagnosis. | 19 of 20 clean. Seed 5 gave a false COOL-01 (R-squared 0.54 and 0.58). | 20-seed evaluation; `RuleEngineTests.HealthyEngine_GetsNoEngineFaultDiagnosis` | Met with limitation. The R-squared cut-off of 0.5 is a documented trade-off. |
| NFR-19 | Memory optimisations do not change results. | Every reported number unchanged on the 20-seed fleet after switching to float values | 20-seed evaluation before and after the change | Met |

### 2.5 Reliability and error handling

| ID | Requirement and target | Measured result | How measured | Status |
| --- | --- | --- | --- | --- |
| NFR-20 | Every malformed CSV row raises `SensorLogFormatException` with its line number, and the UI shows it in a dialog. | Bad number, wrong field count, missing column and empty file all covered | `SensorCsvTests` (FR-03 list); Manual UI check | Met |
| NFR-21 | Invalid limit and rule files fail with a message that names the problem, not a stack trace. | Covered for limits and rules | `DetectorTests.SensorLimits_*`, `RuleEngineTests.InvalidRuleFile_IsRejectedWithAClearError` | Met |
| NFR-22 | Edge cases do not crash the analysis: empty fleet, flat signals, NaN values, short logs. | Covered by tests | `ReportingTests.HtmlReport_WithNoEngines_StillRenders`, `DetectorTests.ZScore_FlatSignal_DoesNotDivideByZero`, `RuleEngineTests.Satisfies_NaNCurrentValueIsNeitherHighLowNorNormal`, `SyntheticDataGeneratorTests.ShortLog_PlannedOnsetsStayInsideTheLog` | Met |
| NFR-23 | Output does not depend on the machine locale (decimal comma). | CSV round trip and evidence text identical under comma-decimal cultures | `SensorCsvTests.RoundTrip_IsUnaffectedByCommaDecimalCulture`, `RuleEngineTests.Evidence_FormatsNumbersInvariantlyUnderGermanCulture` | Met |
| NFR-24 | The parallel analysis gives the same result as the single-threaded one. | Identical | `EngineAnalyzerTests.GroupedOverload_GivesSameResultAsFlat_AndWorksSingleThreaded` | Met |

### 2.6 Maintainability

| ID | Requirement and target | Measured result | How measured | Status |
| --- | --- | --- | --- | --- |
| NFR-25 | `EngineHealth.Core` targets plain `net8.0` and has no UI dependency. | Core builds and is tested without Windows | `src/EngineHealth.Core/EngineHealth.Core.csproj`; test project references Core only | Met |
| NFR-26 | Warnings are errors and nullable reference types are enabled in every project. | Set once for all projects | `Directory.Build.props` (`TreatWarningsAsErrors`, `Nullable`); CI build step | Met |
| NFR-27 | Detectors are added by implementing one interface, without changing the pipeline. | `IAnomalyDetector` with three implementations | `src/EngineHealth.Core/Detection/IAnomalyDetector.cs` | Met |
| NFR-28 | Design choices are recorded with their reasons. | One decision log with sections from data to low-resource tuning | [../DECISIONS.md](../DECISIONS.md) | Met |

### 2.7 Testability

| ID | Requirement and target | Measured result | How measured | Status |
| --- | --- | --- | --- | --- |
| NFR-29 | All Core logic is covered by automated tests that run without Windows and without a UI. | 107 tests across 10 test classes, all passing | `dotnet test`; CI on windows-latest | Met |
| NFR-30 | Test data is reproducible from a seed, so tests need no stored fixtures. | Generated per test from fixed seeds | `tests/EngineHealth.Core.Tests/TestData.cs`; `SyntheticDataGeneratorTests.SameSeed_ProducesIdenticalOutput` | Met |
| NFR-31 | The WinForms layer is checked in some way. | Manual checks only; no automated UI tests | Manual UI check | Met with limitation. See section 3. |

### 2.8 Portability and deployment

| ID | Requirement and target | Measured result | How measured | Status |
| --- | --- | --- | --- | --- |
| NFR-32 | The app ships as one self-contained win-x64 exe that needs no .NET install. | One exe, about 280 MB (uncompressed, ReadyToRun) | `dotnet publish ... -r win-x64 --self-contained true -p:PublishSingleFile=true`; `win-x64.pubxml` | Met |
| NFR-33 | The exe still runs on its own: rule files are embedded as a fallback. | Embedded copies of both JSON files | `src/EngineHealth.App/Ui/ConfigFiles.cs`; Manual UI check | Met |
| NFR-34 | A tagged release publishes the exe and a zip with `rules/` and sample logs. | `release.yml` on `v*` tags | `.github/workflows/release.yml` | Met |
| NFR-35 | Build and tests pass on a clean Windows runner for every push and pull request. | CI green | `.github/workflows/ci.yml` on `windows-latest` | Met |

### 2.9 Configurability

| ID | Requirement and target | Measured result | How measured | Status |
| --- | --- | --- | --- | --- |
| NFR-36 | Sensor limits and troubleshooting rules are changed by editing JSON, with no recompile. | Two files in `rules/`; edits apply on F5 | Manual UI check; `DetectorTests.SensorLimits_ParseJsonWithComments` | Met |
| NFR-37 | The generator is configurable by seed, fleet size and duration. | Seed, engine count and days set in the dialog or the API | `GenerateDataDialog.cs`; `SyntheticDataGeneratorTests` | Met |

### 2.10 Security

| ID | Requirement and target | Measured result | How measured | Status |
| --- | --- | --- | --- | --- |
| NFR-38 | No credentials, tokens or network calls in the app or repository. | None present | Code inspection | Met |
| NFR-39 | The CI workflow runs with read-only repository permissions. | `permissions: contents: read` | `.github/workflows/ci.yml` | Met |
| NFR-40 | Every third-party GitHub Action is pinned to a commit SHA. | All `uses:` lines carry a SHA with the version in a comment | `ci.yml`, `release.yml` | Met |
| NFR-41 | Only the release job can write: `contents: write` is scoped to that job, and the checkout does not persist credentials. | Job-level permission in `release.yml`; `persist-credentials: false` | `.github/workflows/release.yml` | Met |
| NFR-42 | Exported CSV cannot run formulas when opened in a spreadsheet. | Leading `=`, `+`, `-`, `@` prefixed with `'` | `ReportingTests.AnomalyCsv_NeutralisesFormulaInjection` | Met |

### 2.11 Usability

| ID | Requirement and target | Measured result | How measured | Status |
| --- | --- | --- | --- | --- |
| NFR-43 | The UI is DPI-aware and scales on high-DPI and mixed-DPI monitors. | `PerMonitorV2`, `AutoScaleMode.Dpi`, engine rows resize on DPI change | `EngineHealth.App.csproj`, `MainForm.cs`, `EngineListBox.cs`; Manual UI check | Met |
| NFR-44 | Errors are written for the user: plain wording, the line number for CSV faults. | Dialog text names the problem and the line | Manual UI check | Met |
| NFR-45 | Common actions have shortcuts: F5 re-run, Ctrl+E export; a file can be dropped on the window. | Present | `MainForm.cs`; Manual UI check (F5, Ctrl+E). Drop by code inspection | Met |
| NFR-46 | Info-level noise does not bury the charts. | Hidden by default, shown on demand | Manual UI check | Met |

## 3. Out of scope and known limitations

- **Synthetic data only.** Real engines bring sensor dropouts, changing ambient conditions,
  maintenance resets and multi-fault interactions that the generator does not model.
- **Linear 24 h trends.** Accelerating degradation, such as bearing damage, reaches its limit
  sooner than the projection says.
- **Thresholds tuned on the synthetic fleet.** Detection thresholds and rule windows have not
  been checked against field data.
- **Slow drifts are caught late by the detectors.** Coolant leak and oil pump wear are flagged
  at a limit crossing, about a day after onset. The trend predictor covers the gap.
- **One known false positive.** One healthy engine in 20 (seed 5) triggered COOL-01 and two
  low-confidence predictions.
- **Low-resource mode loses the ML.NET row** of the Evaluation tab and the ML.NET detections.
- **No automated UI tests.** The WinForms layer is checked by hand. Tests cover `EngineHealth.Core`
  only.
- **Windows only.** The app is WinForms on win-x64. Core is portable, the UI is not.
- **No live data.** Logs are loaded from files. There is no connection to a controller, no
  alerting and no storage of results between runs.
- **One machine measured.** All figures come from a single i5-12450H laptop. Low-end results are
  simulated with a core count and heap limit, not run on real low-end hardware.
