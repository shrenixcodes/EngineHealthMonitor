using EngineHealth.Core.Models;

namespace EngineHealth.Core.Analysis;

/// <summary>
/// A load-compensated linear trend: value ≈ mean + slope·(t − t̄) + loadCoefficient·(load − load̄).
/// <see cref="RSquared"/> is the share of the variation left after accounting for load that the
/// time trend explains, so a normal daily load cycle does not look like degradation.
/// </summary>
public sealed record Trend(
    Sensor Sensor,
    double SlopePerHour,
    double LoadCoefficient,
    double RSquared,
    DateTime WindowStart,
    DateTime WindowEnd,
    double MeanValue,
    double MeanHours,
    double MeanLoad,
    double MinLoad,
    double MaxLoad,
    int Points)
{
    public double ValueAt(DateTime time, double load) =>
        MeanValue + SlopePerHour * ((time - WindowEnd).TotalHours - MeanHours) + LoadCoefficient * (load - MeanLoad);
}

public static class TrendAnalyzer
{
    public static readonly TimeSpan DefaultBucket = TimeSpan.FromMinutes(30);
    private const int MinimumBuckets = 6;

    /// <summary>
    /// Fits a trend over the last <paramref name="window"/> of <paramref name="readings"/> (time-ordered).
    /// Readings are first reduced to bucket medians, which smooths noise and ignores one-off glitches.
    /// Returns null when there is not enough data.
    /// </summary>
    public static Trend? Fit(IReadOnlyList<SensorReading> readings, Sensor sensor, TimeSpan window, TimeSpan? bucket = null)
    {
        if (readings.Count == 0)
        {
            return null;
        }

        var bucketSize = bucket ?? DefaultBucket;
        var end = readings[^1].Timestamp;
        var start = end - window;
        var compensateLoad = sensor != Sensor.LoadPercent;

        // Readings are time-ordered, so jump straight to the window instead of scanning the whole log.
        var first = EngineLog.FirstIndexAfter(readings, start);
        var points = Enumerable.Range(first, readings.Count - first)
            .Select(i => readings[i])
            .GroupBy(r => (long)((r.Timestamp - start).Ticks / bucketSize.Ticks))
            .Where(g => g.Count() >= 3)
            .Select(g => (
                Hours: g.Average(r => (r.Timestamp - end).TotalHours),
                Load: g.Average(r => r.LoadPercent),
                Value: Statistics.Median(g.Select(r => r.ValueOf(sensor)))))
            .ToList();

        if (points.Count < MinimumBuckets)
        {
            return null;
        }

        var meanX = points.Average(p => p.Hours);
        var meanL = points.Average(p => p.Load);
        var meanY = points.Average(p => p.Value);

        // Centred sums of squares and cross-products.
        double sxx = 0, sll = 0, syy = 0, sxl = 0, sxy = 0, sly = 0;
        foreach (var (hours, load, value) in points)
        {
            double x = hours - meanX, l = load - meanL, y = value - meanY;
            sxx += x * x; sll += l * l; syy += y * y;
            sxl += x * l; sxy += x * y; sly += l * y;
        }

        if (sxx <= 0)
        {
            return null;
        }

        // Load that simply ramps with time cannot be told apart from a time trend; the fit is ill-conditioned.
        if (compensateLoad && sll >= 1e-9 && 1 - sxl * sxl / (sxx * sll) < 0.05)
        {
            return null;
        }

        double slope, loadCoefficient, rSquared;
        var det = sxx * sll - sxl * sxl;
        if (!compensateLoad || sll < 1e-9 || det <= 1e-9 * sxx * sll)
        {
            // Plain least squares on time when load doesn't vary (or is the sensor itself).
            slope = sxy / sxx;
            loadCoefficient = 0;
            rSquared = syy <= 0 ? 0 : sxy * sxy / (sxx * syy);
        }
        else
        {
            // Two-predictor least squares, solved with Cramer's rule on the 2×2 normal equations.
            slope = (sxy * sll - sly * sxl) / det;
            loadCoefficient = (sly * sxx - sxy * sxl) / det;

            var residualFull = points.Sum(p =>
            {
                var r = (p.Value - meanY) - slope * (p.Hours - meanX) - loadCoefficient * (p.Load - meanL);
                return r * r;
            });
            var residualLoadOnly = syy - sly * sly / sll;
            rSquared = residualLoadOnly <= 1e-12 ? 0 : Math.Clamp(1 - residualFull / residualLoadOnly, 0, 1);
        }

        return new Trend(
            sensor, slope, loadCoefficient, rSquared,
            readings[first].Timestamp, end,
            meanY, meanX, meanL, points.Min(p => p.Load), points.Max(p => p.Load), points.Count);
    }
}
