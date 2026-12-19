using EngineHealth.Core.Configuration;
using EngineHealth.Core.Data;
using EngineHealth.Core.Detection;
using EngineHealth.Core.Evaluation;
using EngineHealth.Core.Models;

namespace EngineHealth.Core.Tests;

public class DetectorTests
{
    [Fact]
    public void ZScore_FlagsOnlyTheSpike()
    {
        // Alternating 10/11 has mean 10.5 and std 0.5, so 20 is a z-score of 19.
        var values = Enumerable.Range(0, 100).Select(i => i % 2 == 0 ? 10.0 : 11.0).ToArray();
        values[70] = 20;

        var anomaly = Assert.Single(new RollingZScoreDetector(window: 10).Detect(TestData.Series(Sensor.CoolantTempC, values)));

        Assert.Equal(70, (anomaly.Timestamp - new DateTime(2025, 1, 1)).TotalMinutes);
        Assert.Equal(19, anomaly.Score, 6);
        Assert.Equal(Severity.Warning, anomaly.Severity);
    }

    [Fact]
    public void ZScore_SmallDeviation_IsInfoNotWarning()
    {
        var values = Enumerable.Range(0, 40).Select(i => i % 2 == 0 ? 10.0 : 11.0).ToArray();
        values[30] = 12.6; // z = 4.2: above 3, below the warning level of 6.

        var anomaly = Assert.Single(new RollingZScoreDetector(window: 10).Detect(TestData.Series(Sensor.CoolantTempC, values)));

        Assert.Equal(Severity.Info, anomaly.Severity);
    }

    [Fact]
    public void ZScore_IgnoresReadingsBeforeWindowIsFull()
    {
        var values = new double[] { 500, 10, 11, 10, 11, 10 };

        Assert.Empty(new RollingZScoreDetector(window: 5).Detect(TestData.Series(Sensor.CoolantTempC, values)));
    }

    [Fact]
    public void ZScore_FlatSignal_DoesNotDivideByZero()
    {
        var values = Enumerable.Repeat(4.5, 200).ToArray();

        Assert.Empty(new RollingZScoreDetector().Detect(TestData.Series(Sensor.OilPressureBar, values)));
    }

    [Fact]
    public void MlNetSpike_FlagsLargeSpikeInNoise()
    {
        var values = TestData.Noisy(400, 85, 0.5);
        values[300] = 140;

        var anomalies = new MlNetSpikeDetector().Detect(TestData.Series(Sensor.CoolantTempC, values));

        Assert.Contains(anomalies, a => a.Value == 140 && a.Severity == Severity.Warning);
    }

    [Fact]
    public void StaticLimits_ClassifyHighAndLowBounds()
    {
        var limits = TestData.Limits;

        Assert.Null(limits.For(Sensor.CoolantTempC).Classify(85));
        Assert.Equal(Severity.Warning, limits.For(Sensor.CoolantTempC).Classify(96));
        Assert.Equal(Severity.Critical, limits.For(Sensor.CoolantTempC).Classify(102));
        Assert.Equal(Severity.Warning, limits.For(Sensor.OilPressureBar).Classify(2.9));
        Assert.Equal(Severity.Critical, limits.For(Sensor.OilPressureBar).Classify(1.5));
    }

    [Fact]
    public void SensorLimits_ParseJsonWithComments()
    {
        var limits = SensorLimits.Parse("""
            // comment
            { "VibrationMmS": { "warningHigh": 7.1, "criticalHigh": 11.2 } }
            """);

        Assert.Equal(7.1, limits.For(Sensor.VibrationMmS).WarningHigh);
        Assert.Same(SensorLimit.None, limits.For(Sensor.Rpm));
    }

    [Fact]
    public void Merger_KeepsHighestSeverityAndNamesAllDetectors()
    {
        var t = new DateTime(2025, 1, 1);
        var merged = AnomalyMerger.Merge(
        [
            new Anomaly("GEN-01", Sensor.CoolantTempC, t, 140, Severity.Warning, "ZScore", 12),
            new Anomaly("GEN-01", Sensor.CoolantTempC, t, 140, Severity.Critical, "Limits", 140),
            new Anomaly("GEN-01", Sensor.OilTempC, t, 99, Severity.Info, "ZScore", 3.5),
        ]);

        Assert.Equal(2, merged.Count);
        var coolant = merged.Single(a => a.Sensor == Sensor.CoolantTempC);
        Assert.Equal(Severity.Critical, coolant.Severity);
        Assert.Equal("Limits+ZScore", coolant.DetectorName);
    }

    public static TheoryData<FaultType> InjectedFaults =>
        [FaultType.CoolantLeak, FaultType.OilPumpWear, FaultType.BearingWear, FaultType.InjectorFault, FaultType.SensorGlitch];

    [Theory]
    [MemberData(nameof(InjectedFaults))]
    public void EachInjectedFault_IsDetectedAtWarningLevel(FaultType fault)
    {
        var start = new GeneratorOptions().Start;
        var injection = fault == FaultType.SensorGlitch
            ? new FaultInjection("GEN-01", fault, start.AddHours(30), GlitchSensor: Sensor.ExhaustGasTempC)
            : new FaultInjection("GEN-01", fault, start.AddHours(24));
        var data = SyntheticDataGenerator.Generate(new GeneratorOptions { EngineCount = 1, Days = 3, Seed = 5, Faults = [injection] });

        var detection = new DetectionPipeline(
            [new RollingZScoreDetector(), new MlNetSpikeDetector(), new StaticLimitDetector(TestData.Limits)])
            .Run(EngineLog.GroupByEngine(data.Readings));
        var report = DetectorEvaluator.Evaluate(data.Readings, new Dictionary<string, IReadOnlyList<Anomaly>> { ["Combined"] = detection.Merged });

        var result = report.Detectors.Single().Faults.Single(f => f.Fault == fault);
        Assert.Equal(1, result.Episodes);
        Assert.Equal(1, result.Detected);
    }

    [Fact]
    public void ZScore_StuckHighMagnitudeSensor_RaisesNothing()
    {
        // Constant 1500.7 with one 0.01 blip: the old running sums left a tiny spurious std and a huge z.
        var values = Enumerable.Repeat(1500.7, 300).ToArray();
        values[150] = 1500.71;

        Assert.Empty(new RollingZScoreDetector().Detect(TestData.Series(Sensor.Rpm, values)));
    }

    [Fact]
    public void ZScore_ConstantRpm_RaisesNothing()
    {
        var values = Enumerable.Repeat(1500.1, 300).ToArray();

        Assert.Empty(new RollingZScoreDetector().Detect(TestData.Series(Sensor.Rpm, values)));
    }

    [Fact]
    public void Pipeline_RejectsDuplicateDetectorNames()
    {
        var ex = Assert.Throws<ArgumentException>(() => new DetectionPipeline([new RollingZScoreDetector(), new RollingZScoreDetector(30)]));

        Assert.Contains("ZScore", ex.Message);
    }

    [Fact]
    public void Merger_SeverityTie_KeepsAlphabeticallyFirstDetector()
    {
        var t = new DateTime(2025, 1, 1);
        var a = new Anomaly("GEN-01", Sensor.CoolantTempC, t, 140, Severity.Warning, "Zeta", 1);
        var b = new Anomaly("GEN-01", Sensor.CoolantTempC, t, 141, Severity.Warning, "Alpha", 2);

        Assert.Equal(141, AnomalyMerger.Merge([a, b]).Single().Value);
        Assert.Equal(141, AnomalyMerger.Merge([b, a]).Single().Value);
    }

    [Fact]
    public void SensorLimits_WarningAboveCritical_NamesTheSensor()
    {
        var ex = Assert.Throws<InvalidDataException>(() =>
            SensorLimits.Parse("""{ "CoolantTempC": { "warningHigh": 110, "criticalHigh": 100 } }"""));

        Assert.Contains("CoolantTempC", ex.Message);
    }

    [Fact]
    public void SensorLimits_WarningLowBelowCritical_IsRejected()
    {
        Assert.Throws<InvalidDataException>(() =>
            SensorLimits.Parse("""{ "OilPressureBar": { "warningLow": 1.0, "criticalLow": 2.0 } }"""));
    }

    [Fact]
    public void SensorLimits_UnknownSensor_BecomesInvalidDataException()
    {
        var ex = Assert.Throws<InvalidDataException>(() => SensorLimits.Parse("""{ "Flux": { "warningHigh": 1 } }"""));

        Assert.IsAssignableFrom<System.Text.Json.JsonException>(ex.InnerException);
    }
}
