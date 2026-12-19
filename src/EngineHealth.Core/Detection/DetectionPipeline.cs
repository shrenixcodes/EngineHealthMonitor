using System.Collections.Concurrent;
using EngineHealth.Core.Models;

namespace EngineHealth.Core.Detection;

public sealed record DetectionResult(
    IReadOnlyDictionary<string, IReadOnlyList<Anomaly>> ByDetector,
    IReadOnlyList<Anomaly> Merged);

/// <summary>Runs every detector over every monitored sensor of every engine, in parallel.</summary>
public sealed class DetectionPipeline(IReadOnlyList<IAnomalyDetector> detectors)
{
    public IReadOnlyList<IAnomalyDetector> Detectors { get; } = detectors
        .GroupBy(d => d.Name).FirstOrDefault(g => g.Count() > 1) is { } duplicate
            ? throw new ArgumentException($"Two detectors share the name '{duplicate.Key}'; detector names must be unique.", nameof(detectors))
            : detectors;

    public DetectionResult Run(
        IReadOnlyDictionary<string, IReadOnlyList<SensorReading>> engines,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default,
        int maxDegreeOfParallelism = -1)
    {
        // One job per engine and sensor: the series is built once, shared by every detector, and can be
        // collected as soon as the job ends. Timestamps are shared by all sensors of an engine.
        var jobs = (
            from engine in engines
            let times = engine.Value.Select(r => r.Timestamp).ToArray()
            from sensor in Sensors.Monitored
            select (EngineId: engine.Key, Readings: engine.Value, Times: times, Sensor: sensor)).ToList();

        var found = Detectors.ToDictionary(d => d.Name, _ => new ConcurrentBag<Anomaly>());
        var done = 0;

        Parallel.ForEach(jobs, new ParallelOptions { CancellationToken = cancellationToken, MaxDegreeOfParallelism = maxDegreeOfParallelism }, job =>
        {
            var values = new double[job.Readings.Count];
            for (var i = 0; i < values.Length; i++)
            {
                values[i] = job.Readings[i].ValueOf(job.Sensor);
            }

            var series = new SensorSeries(job.EngineId, job.Sensor, job.Times, values);
            foreach (var detector in Detectors)
            {
                foreach (var anomaly in detector.Detect(series))
                {
                    found[detector.Name].Add(anomaly);
                }
            }

            progress?.Report((double)Interlocked.Increment(ref done) / jobs.Count);
        });

        var byDetector = found.ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlyList<Anomaly>)pair.Value.OrderBy(a => a.EngineId, StringComparer.Ordinal).ThenBy(a => a.Timestamp).ThenBy(a => a.Sensor).ToList());

        return new DetectionResult(byDetector, AnomalyMerger.Merge(byDetector.Values.SelectMany(a => a)));
    }
}
