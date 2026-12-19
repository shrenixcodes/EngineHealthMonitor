using EngineHealth.Core.Models;

namespace EngineHealth.Core.Detection;

/// <summary>
/// Flags readings that sit more than <c>threshold</c> standard deviations away from the mean of the
/// previous <c>window</c> readings. Good at sudden jumps; blind to slow drift by design.
/// </summary>
public sealed class RollingZScoreDetector(int window = 60, double threshold = 3.0, double warningThreshold = 6.0)
    : IAnomalyDetector
{
    public const string DetectorName = "ZScore";

    public string Name => DetectorName;

    public int Window { get; } = window >= 2 ? window : throw new ArgumentOutOfRangeException(nameof(window));

    public IReadOnlyList<Anomaly> Detect(SensorSeries series)
    {
        var values = series.Values;
        var anomalies = new List<Anomaly>();

        // Running sums let each step cost O(1) instead of re-scanning the window. They hold deviations
        // from a reference value, so large near-constant signals (rpm ~1500) don't cancel catastrophically.
        var reference = values.Length > 0 ? values[0] : 0;
        double sum = 0, sumSquares = 0;
        for (var i = 0; i < values.Length; i++)
        {
            if (i >= Window)
            {
                var meanOffset = sum / Window;
                var mean = reference + meanOffset;
                var variance = Math.Max(0, sumSquares / Window - meanOffset * meanOffset);
                var std = Math.Sqrt(variance);
                if (std > 1e-9 * Math.Max(1, Math.Abs(mean)))
                {
                    var z = (values[i] - mean) / std;
                    if (Math.Abs(z) > threshold)
                    {
                        var severity = Math.Abs(z) >= warningThreshold ? Severity.Warning : Severity.Info;
                        anomalies.Add(new Anomaly(series.EngineId, series.Sensor, series.Times[i], values[i], severity, Name, z));
                    }
                }

                var leaving = values[i - Window] - reference;
                sum -= leaving;
                sumSquares -= leaving * leaving;
            }

            var deviation = values[i] - reference;
            sum += deviation;
            sumSquares += deviation * deviation;
        }

        return anomalies;
    }
}
