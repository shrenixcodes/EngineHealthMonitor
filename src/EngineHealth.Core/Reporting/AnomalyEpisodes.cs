using EngineHealth.Core.Models;

namespace EngineHealth.Core.Reporting;

/// <summary>A run of alarms on one sensor, close enough together to be one event.</summary>
public sealed record AnomalyEpisode(
    string EngineId,
    Sensor Sensor,
    DateTime Start,
    DateTime End,
    int Count,
    Severity Severity,
    double PeakValue,
    string Detectors);

public static class AnomalyEpisodes
{
    /// <summary>
    /// Groups Warning+ anomalies per engine and sensor, starting a new episode whenever the gap
    /// to the previous alarm exceeds <paramref name="maxGap"/>. Thousands of per-minute limit
    /// alarms become a handful of readable events.
    /// </summary>
    public static IReadOnlyList<AnomalyEpisode> Group(IEnumerable<Anomaly> anomalies, TimeSpan? maxGap = null)
    {
        var gap = maxGap ?? TimeSpan.FromMinutes(10);
        var episodes = new List<AnomalyEpisode>();

        foreach (var series in anomalies.Where(a => a.Severity >= Severity.Warning).GroupBy(a => (a.EngineId, a.Sensor)))
        {
            var current = new List<Anomaly>();
            foreach (var anomaly in series.OrderBy(a => a.Timestamp))
            {
                if (current.Count > 0 && anomaly.Timestamp - current[^1].Timestamp > gap)
                {
                    episodes.Add(ToEpisode(current));
                    current = [];
                }

                current.Add(anomaly);
            }

            if (current.Count > 0)
            {
                episodes.Add(ToEpisode(current));
            }
        }

        return episodes
            .OrderBy(e => e.EngineId, StringComparer.Ordinal)
            .ThenBy(e => e.Start)
            .ToList();
    }

    private static AnomalyEpisode ToEpisode(List<Anomaly> run)
    {
        // "Peak" means furthest from the run's median, so it works for low limits (oil pressure) too.
        var median = run.Select(a => a.Value).Order().ElementAt(run.Count / 2);
        var peak = run.MaxBy(a => Math.Abs(a.Value - median))!.Value;
        var detectors = run
            .SelectMany(a => a.DetectorName.Split('+'))
            .Distinct()
            .Order(StringComparer.Ordinal);

        return new AnomalyEpisode(
            run[0].EngineId,
            run[0].Sensor,
            run[0].Timestamp,
            run[^1].Timestamp,
            run.Count,
            run.Max(a => a.Severity),
            peak,
            string.Join(", ", detectors));
    }
}
