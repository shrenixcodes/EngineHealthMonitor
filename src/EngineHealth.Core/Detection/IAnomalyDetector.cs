using EngineHealth.Core.Models;

namespace EngineHealth.Core.Detection;

public interface IAnomalyDetector
{
    string Name { get; }

    IReadOnlyList<Anomaly> Detect(SensorSeries series);
}
