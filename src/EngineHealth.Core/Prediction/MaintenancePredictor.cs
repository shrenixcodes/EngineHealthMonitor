using System.Globalization;
using EngineHealth.Core.Analysis;
using EngineHealth.Core.Configuration;
using EngineHealth.Core.Models;

namespace EngineHealth.Core.Prediction;

public enum PredictionConfidence
{
    Medium,
    High,
}

/// <summary>When a degrading sensor is expected to reach its critical limit.</summary>
public sealed record MaintenancePrediction(
    string EngineId,
    Sensor Sensor,
    Trend Trend,
    double CriticalLimit,
    double ReferenceLoad,
    double CurrentValue,
    double HoursToCritical,
    DateTime EstimatedCriticalAt)
{
    public PredictionConfidence Confidence => Trend.RSquared >= 0.8 ? PredictionConfidence.High : PredictionConfidence.Medium;

    public bool AlreadyCritical => HoursToCritical <= 0;

    public string Summary => AlreadyCritical
        ? string.Create(CultureInfo.InvariantCulture, $"{Sensor.DisplayName()} is already at or beyond its critical limit ({CriticalLimit:0.##} {Sensor.Unit()})")
        : string.Create(CultureInfo.InvariantCulture, $"{Sensor.DisplayName()} reaches critical in ~{HoursToCritical:0} operating hours");

    /// <summary>The fitted line, from the start of the fit window to the projected crossing, at the reference load.</summary>
    public double ProjectedValueAt(DateTime time) => Trend.ValueAt(time, ReferenceLoad);
}

public sealed record PredictionOptions
{
    public TimeSpan Window { get; init; } = TimeSpan.FromHours(24);
    public double MinRSquared { get; init; } = 0.5;

    /// <summary>Crossings further out than this are not actionable and are left out.</summary>
    public double MaxHorizonHours { get; init; } = 30 * 24;
}

/// <summary>
/// Fits a load-compensated linear trend per sensor and projects when it crosses the critical limit.
/// Fits with R² below <see cref="PredictionOptions.MinRSquared"/> are dropped rather than shown.
/// </summary>
public sealed class MaintenancePredictor(SensorLimits limits, PredictionOptions? options = null)
{
    public PredictionOptions Options { get; } = options ?? new PredictionOptions();

    public IReadOnlyList<MaintenancePrediction> Predict(string engineId, IReadOnlyList<SensorReading> readings)
    {
        var predictions = new List<MaintenancePrediction>();
        foreach (var sensor in Sensors.Monitored)
        {
            if (TrendAnalyzer.Fit(readings, sensor, Options.Window) is { } trend
                && trend.RSquared >= Options.MinRSquared
                && Project(engineId, trend, limits.For(sensor)) is { } prediction
                && prediction.HoursToCritical <= Options.MaxHorizonHours)
            {
                predictions.Add(prediction);
            }
        }

        return predictions.OrderBy(p => p.HoursToCritical).ToList();
    }

    public static MaintenancePrediction? Project(string engineId, Trend trend, SensorLimit limit)
    {
        var rising = trend.SlopePerHour > 0;
        double? critical = rising ? limit.CriticalHigh : limit.CriticalLow;
        if (critical is not { } threshold || trend.SlopePerHour == 0)
        {
            return null;
        }

        // Project at whichever end of the observed load range pushes the value closer to the limit:
        // the engine will see that load again within a day, so it is the honest worst case.
        var atMin = trend.ValueAt(trend.WindowEnd, trend.MinLoad);
        var atMax = trend.ValueAt(trend.WindowEnd, trend.MaxLoad);
        var (current, referenceLoad) = rising == (atMax >= atMin) ? (atMax, trend.MaxLoad) : (atMin, trend.MinLoad);

        var hours = Math.Max(0, (threshold - current) / trend.SlopePerHour);
        return new MaintenancePrediction(
            engineId, trend.Sensor, trend, threshold, referenceLoad, current, hours, trend.WindowEnd.AddHours(hours));
    }
}
