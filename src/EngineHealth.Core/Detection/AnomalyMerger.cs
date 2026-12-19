using EngineHealth.Core.Models;

namespace EngineHealth.Core.Detection;

public static class AnomalyMerger
{
    /// <summary>
    /// Collapses anomalies that several detectors raised for the same engine, sensor and minute into
    /// one record that keeps the highest severity and names every detector that fired.
    /// </summary>
    public static IReadOnlyList<Anomaly> Merge(IEnumerable<Anomaly> anomalies) =>
        anomalies
            .GroupBy(a => (a.EngineId, a.Sensor, a.Timestamp))
            .Select(group =>
            {
                // Ties on severity go to the alphabetically first detector so output doesn't depend on input order.
                var strongest = group.OrderByDescending(a => a.Severity).ThenBy(a => a.DetectorName, StringComparer.Ordinal).First();
                var detectors = string.Join("+", group.Select(a => a.DetectorName).Distinct().Order(StringComparer.Ordinal));
                return strongest with { DetectorName = detectors };
            })
            .OrderBy(a => a.EngineId, StringComparer.Ordinal)
            .ThenBy(a => a.Timestamp)
            .ThenBy(a => a.Sensor)
            .ToList();
}
