using System.Globalization;
using EngineHealth.Core.Analysis;
using EngineHealth.Core.Configuration;
using EngineHealth.Core.Models;
using EngineHealth.Core.Prediction;

namespace EngineHealth.Core.Tests;

public class PredictionTests
{
    private static readonly DateTime Start = new(2025, 1, 1);

    private static List<SensorReading> Readings(int hours, Func<double, double> coolantAtHour, Func<double, double>? loadAtHour = null) =>
        Enumerable.Range(0, hours * 60)
            .Select(m => new SensorReading
            {
                Timestamp = Start.AddMinutes(m),
                EngineId = "GEN-01",
                LoadPercent = loadAtHour?.Invoke(m / 60.0) ?? 60,
                CoolantTempC = coolantAtHour(m / 60.0),
                OilPressureBar = 4.5,
            })
            .ToList();

    private static Trend LinearTrend(double slopePerHour, double valueNow, double rSquared = 0.95) =>
        new(Sensor.CoolantTempC, slopePerHour, 0, rSquared, Start, Start.AddHours(24), valueNow, 0, 60, 60, 60, 48);

    [Fact]
    public void Trend_RecoversSlopeOfALinearSignal()
    {
        var trend = TrendAnalyzer.Fit(Readings(24, h => 80 + 0.5 * h), Sensor.CoolantTempC, TimeSpan.FromHours(24))!;

        Assert.Equal(0.5, trend.SlopePerHour, 3);
        Assert.Equal(1.0, trend.RSquared, 3);
        Assert.Equal(80 + 0.5 * (24 - 1.0 / 60), trend.ValueAt(trend.WindowEnd, 60), 1);
    }

    [Fact]
    public void Trend_LoadDrivenDailyCycle_IsNotMistakenForDegradation()
    {
        // Coolant follows load exactly; load swings over the day. No real degradation.
        Func<double, double> load = h => 60 + 25 * Math.Sin(2 * Math.PI * (h - 3) / 24);
        var trend = TrendAnalyzer.Fit(Readings(24, h => 76 + 0.13 * load(h), load), Sensor.CoolantTempC, TimeSpan.FromHours(24))!;

        Assert.Equal(0.13, trend.LoadCoefficient, 2);
        Assert.True(trend.RSquared < 0.5, $"R² was {trend.RSquared:F2}");
    }

    [Fact]
    public void Project_RisingTowardsHighLimit_ComputesHoursToCritical()
    {
        var limit = new SensorLimit(null, null, 95, 102);

        var prediction = MaintenancePredictor.Project("GEN-01", LinearTrend(0.5, 92), limit)!;

        Assert.Equal(20, prediction.HoursToCritical, 6);
        Assert.Equal(Start.AddHours(44), prediction.EstimatedCriticalAt);
        Assert.Equal(PredictionConfidence.High, prediction.Confidence);
        Assert.Contains("~20 operating hours", prediction.Summary);
    }

    [Fact]
    public void Project_FallingTowardsLowLimit_ComputesHoursToCritical()
    {
        var limit = new SensorLimit(3.0, 2.0, null, null);
        var trend = LinearTrend(-0.05, 3.5) with { Sensor = Sensor.OilPressureBar };

        Assert.Equal(30, MaintenancePredictor.Project("GEN-01", trend, limit)!.HoursToCritical, 6);
    }

    [Fact]
    public void Project_AlreadyPastLimit_IsZeroHours()
    {
        var prediction = MaintenancePredictor.Project("GEN-01", LinearTrend(0.5, 104), new SensorLimit(null, null, 95, 102))!;

        Assert.True(prediction.AlreadyCritical);
        Assert.Equal(0, prediction.HoursToCritical);
    }

    [Fact]
    public void Project_TrendAwayFromTheOnlyLimit_HasNoPrediction()
    {
        Assert.Null(MaintenancePredictor.Project("GEN-01", LinearTrend(-0.5, 85), new SensorLimit(null, null, 95, 102)));
    }

    [Fact]
    public void Predict_PoorFit_IsHidden()
    {
        // Pure alternating noise: slope ≈ 0, R² ≈ 0.
        var readings = Readings(24, h => 85 + ((int)(h * 60) % 2 == 0 ? 3 : -3) + 0.001 * h);

        Assert.Empty(new MaintenancePredictor(TestData.Limits).Predict("GEN-01", readings));
    }

    [Fact]
    public void Predict_ClearDrift_IsReported()
    {
        var predictions = new MaintenancePredictor(TestData.Limits).Predict("GEN-01", Readings(24, h => 82 + 0.4 * h));

        var coolant = Assert.Single(predictions);
        Assert.Equal(Sensor.CoolantTempC, coolant.Sensor);
        Assert.Equal((102 - (82 + 0.4 * (24 - 1.0 / 60))) / 0.4, coolant.HoursToCritical, 0);
    }

    [Fact]
    public void Trend_LoadRampingWithTime_CannotBeSeparated()
    {
        var trend = TrendAnalyzer.Fit(Readings(24, h => 80 + 0.5 * h, h => 40 + 2 * h), Sensor.CoolantTempC, TimeSpan.FromHours(24));

        Assert.Null(trend);
    }

    [Fact]
    public void Summary_UsesInvariantCultureWhateverTheCurrentOne()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            var already = MaintenancePredictor.Project("GEN-01", LinearTrend(0.5, 120), new SensorLimit(null, null, 95, 102.5))!;

            Assert.Contains("102.5", already.Summary);
            Assert.DoesNotContain("102,5", already.Summary);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }
}
