using EngineHealth.Core.Configuration;
using EngineHealth.Core.Models;

namespace EngineHealth.Core.Detection;

/// <summary>Flags every reading outside the configured warning/critical limits.</summary>
public sealed class StaticLimitDetector(SensorLimits limits) : IAnomalyDetector
{
    public const string DetectorName = "Limits";

    public string Name => DetectorName;

    public IReadOnlyList<Anomaly> Detect(SensorSeries series)
    {
        var limit = limits.For(series.Sensor);
        var anomalies = new List<Anomaly>();
        for (var i = 0; i < series.Count; i++)
        {
            if (limit.Classify(series.Values[i]) is { } severity)
            {
                anomalies.Add(new Anomaly(series.EngineId, series.Sensor, series.Times[i], series.Values[i], severity, Name, series.Values[i]));
            }
        }

        return anomalies;
    }
}
