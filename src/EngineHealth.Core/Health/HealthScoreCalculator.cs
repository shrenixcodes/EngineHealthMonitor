using EngineHealth.Core.Analysis;
using EngineHealth.Core.Configuration;
using EngineHealth.Core.Models;
using EngineHealth.Core.Prediction;

namespace EngineHealth.Core.Health;

public enum HealthBand
{
    Good,
    Degraded,
    Poor,
}

public sealed record HealthScore(int Value, double AnomalyPenalty, double LimitPenalty, double TrendPenalty, Sensor? WorstSensor)
{
    public HealthBand Band => Value switch
    {
        >= HealthScoreCalculator.GoodFrom => HealthBand.Good,
        >= HealthScoreCalculator.DegradedFrom => HealthBand.Degraded,
        _ => HealthBand.Poor,
    };
}

/// <summary>
/// score = clamp(100 − anomalyPenalty − limitPenalty − trendPenalty, 0, 100), where
/// <list type="bullet">
/// <item>anomalyPenalty = min(50, Σ severity weight of anomalies in the recent window)
///   with weights Info 0.05, Warning 0.5, Critical 2;</item>
/// <item>limitPenalty = worst sensor's position against its limits right now: 0 when normal,
///   20 → 50 across the warning band (linear towards the critical limit), 50 at or past critical;</item>
/// <item>trendPenalty = 30 × (1 − hours to critical / 168) for the soonest reliable prediction,
///   i.e. 30 when a limit is about to be crossed, fading to 0 for crossings a week or more away.</item>
/// </list>
/// The README explains the reasoning behind the weights.
/// </summary>
public sealed class HealthScoreCalculator(SensorLimits limits, TimeSpan? recentWindow = null)
{
    public const int GoodFrom = 80;
    public const int DegradedFrom = 50;

    private const double MaxAnomalyPenalty = 50;
    private const double MaxLimitPenalty = 50;
    private const double WarningEntryPenalty = 20;
    private const double MaxTrendPenalty = 30;
    private const double TrendHorizonHours = 7 * 24;

    // "Now" is the median of the last 15 minutes, so a single glitch can't swing the score.
    private const int CurrentValueSamples = 15;

    public TimeSpan RecentWindow { get; } = recentWindow ?? TimeSpan.FromHours(24);

    public HealthScore Calculate(
        IReadOnlyList<SensorReading> readings,
        IEnumerable<Anomaly> engineAnomalies,
        IEnumerable<MaintenancePrediction>? predictions = null)
    {
        if (readings.Count == 0)
        {
            return new HealthScore(100, 0, 0, 0, null);
        }

        var since = readings[^1].Timestamp - RecentWindow;
        var weighted = engineAnomalies.Where(a => a.Timestamp > since).Sum(a => Weight(a.Severity));
        var anomalyPenalty = Math.Min(MaxAnomalyPenalty, weighted);

        double limitPenalty = 0;
        Sensor? worst = null;
        var tail = readings.Skip(Math.Max(0, readings.Count - CurrentValueSamples)).ToList();
        foreach (var sensor in Sensors.Monitored)
        {
            var current = Statistics.Median(tail.Select(r => r.ValueOf(sensor)));
            var penalty = LimitPenalty(limits.For(sensor), current);
            if (penalty > limitPenalty)
            {
                limitPenalty = penalty;
                worst = sensor;
            }
        }

        var soonest = predictions?.MinBy(p => p.HoursToCritical);
        var trendPenalty = soonest is null ? 0 : MaxTrendPenalty * Math.Clamp(1 - soonest.HoursToCritical / TrendHorizonHours, 0, 1);
        worst ??= soonest?.Sensor;

        var score = (int)Math.Round(Math.Clamp(100 - anomalyPenalty - limitPenalty - trendPenalty, 0, 100));
        return new HealthScore(score, anomalyPenalty, limitPenalty, trendPenalty, worst);
    }

    public static double Weight(Severity severity) => severity switch
    {
        Severity.Critical => 2,
        Severity.Warning => 0.5,
        _ => 0.05,
    };

    public static double LimitPenalty(SensorLimit limit, double value)
    {
        var high = BandPosition(value, limit.WarningHigh, limit.CriticalHigh);
        var low = BandPosition(-value, -limit.WarningLow, -limit.CriticalLow);
        var position = Math.Max(high, low);
        return position < 0 ? 0 : WarningEntryPenalty + (MaxLimitPenalty - WarningEntryPenalty) * position;
    }

    // −1 below warning, 0..1 across the warning band, 1 at or past critical (for an upper limit).
    private static double BandPosition(double value, double? warning, double? critical)
    {
        if (warning is not { } w || value < w)
        {
            return critical is { } c && value >= c ? 1 : -1;
        }

        if (critical is not { } crit)
        {
            return 0;
        }

        // Degenerate config (critical not beyond warning): being past critical still counts as critical.
        if (crit <= w)
        {
            return value >= crit ? 1 : 0;
        }

        return Math.Clamp((value - w) / (crit - w), 0, 1);
    }
}
