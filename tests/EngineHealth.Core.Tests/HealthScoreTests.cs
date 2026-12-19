using EngineHealth.Core.Configuration;
using EngineHealth.Core.Health;
using EngineHealth.Core.Models;

namespace EngineHealth.Core.Tests;

public class HealthScoreTests
{
    private static readonly DateTime Start = new(2025, 1, 1);
    private static readonly HealthScoreCalculator Calculator = new(TestData.Limits);

    private static List<SensorReading> Readings(double coolant = 85, double oilPressure = 4.5) =>
        Enumerable.Range(0, 120)
            .Select(m => new SensorReading
            {
                Timestamp = Start.AddMinutes(m),
                EngineId = "GEN-01",
                LoadPercent = 60,
                CoolantTempC = coolant,
                OilPressureBar = oilPressure,
                OilTempC = 95,
                ExhaustGasTempC = 480,
                VibrationMmS = 2.5,
                FuelRateLph = 150,
            })
            .ToList();

    private static IEnumerable<Anomaly> Anomalies(int count, Severity severity) =>
        Enumerable.Range(0, count).Select(i =>
            new Anomaly("GEN-01", Sensor.CoolantTempC, Start.AddMinutes(i % 120), 0, severity, "Test", 0));

    [Fact]
    public void HealthyEngine_ScoresFullMarks()
    {
        var score = Calculator.Calculate(Readings(), []);

        Assert.Equal(100, score.Value);
        Assert.Equal(HealthBand.Good, score.Band);
    }

    [Fact]
    public void ScoreNeverDropsBelowZero()
    {
        var score = Calculator.Calculate(Readings(coolant: 110, oilPressure: 1.0), Anomalies(5_000, Severity.Critical));

        Assert.Equal(0, score.Value);
        Assert.Equal(HealthBand.Poor, score.Band);
    }

    [Theory]
    [InlineData(0, Severity.Info)]
    [InlineData(10, Severity.Warning)]
    [InlineData(10_000, Severity.Critical)]
    public void ScoreStaysWithinBounds(int anomalyCount, Severity severity)
    {
        var score = Calculator.Calculate(Readings(coolant: 98), Anomalies(anomalyCount, severity));

        Assert.InRange(score.Value, 0, 100);
    }

    [Fact]
    public void MoreSevereAnomalies_LowerTheScore()
    {
        var info = Calculator.Calculate(Readings(), Anomalies(20, Severity.Info)).Value;
        var critical = Calculator.Calculate(Readings(), Anomalies(20, Severity.Critical)).Value;

        Assert.True(critical < info);
    }

    [Fact]
    public void OldAnomalies_OutsideRecentWindow_AreIgnored()
    {
        var old = new Anomaly("GEN-01", Sensor.CoolantTempC, Start.AddDays(-3), 0, Severity.Critical, "Test", 0);

        Assert.Equal(100, Calculator.Calculate(Readings(), [old]).Value);
    }

    [Theory]
    [InlineData(85, 0)]       // normal
    [InlineData(95, 20)]      // just entered the warning band
    [InlineData(98.5, 35)]    // halfway to critical
    [InlineData(102, 50)]     // at critical
    [InlineData(130, 50)]     // far past critical: capped
    public void LimitPenalty_ScalesAcrossTheWarningBand(double coolant, double expected)
    {
        Assert.Equal(expected, HealthScoreCalculator.LimitPenalty(TestData.Limits.For(Sensor.CoolantTempC), coolant), 6);
    }

    [Fact]
    public void LimitPenalty_WorksForLowLimits()
    {
        var oil = TestData.Limits.For(Sensor.OilPressureBar);

        Assert.Equal(0, HealthScoreCalculator.LimitPenalty(oil, 4.5));
        Assert.Equal(35, HealthScoreCalculator.LimitPenalty(oil, 2.5), 6);
        Assert.Equal(50, HealthScoreCalculator.LimitPenalty(oil, 1.0), 6);
    }

    [Fact]
    public void LimitPenalty_NoLimits_IsZero()
    {
        Assert.Equal(0, HealthScoreCalculator.LimitPenalty(SensorLimit.None, 1e6));
    }

    [Fact]
    public void LimitPenalty_DegenerateBand_AtCriticalIsFullPenalty()
    {
        var limit = new SensorLimit(null, null, 100, 90);

        Assert.Equal(50, HealthScoreCalculator.LimitPenalty(limit, 95), 6);
        Assert.Equal(50, HealthScoreCalculator.LimitPenalty(limit, 100), 6);
        Assert.Equal(0, HealthScoreCalculator.LimitPenalty(limit, 80), 6);
    }
}
