using System.Collections.Concurrent;
using EngineHealth.Core.Models;

namespace EngineHealth.Core.Detection;

public sealed record DetectionResult(
    IReadOnlyDictionary<string, IReadOnlyList<Anomaly>> ByDetector,
    IReadOnlyList<Anomaly> Merged);

/// <summary>Runs every detector over every monitored sensor of every engine, in parallel.</summary>
public sealed class DetectionPipeline(IReadOnlyList<IAnomalyDetector> detectors)
{
    public IReadOnlyList<IAnomalyDetector> Detectors { get; } = detectors;

    public DetectionResult Run(
        IReadOnlyDictionary<string, IReadOnlyList<SensorReading>> engines,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var jobs = (
            from engine in engines
            from sensor in Sensors.Monitored
            from detector in Detectors
            select (Series: SensorSeries.From(engine.Key, sensor, engine.Value), Detector: detector)).ToList();

        var found = Detectors.ToDictionary(d => d.Name, _ => new ConcurrentBag<Anomaly>());
        var done = 0;

        Parallel.ForEach(jobs, new ParallelOptions { CancellationToken = cancellationToken }, job =>
        {
            foreach (var anomaly in job.Detector.Detect(job.Series))
            {
                found[job.Detector.Name].Add(anomaly);
            }

            progress?.Report((double)Interlocked.Increment(ref done) / jobs.Count);
        });

        var byDetector = found.ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlyList<Anomaly>)pair.Value.OrderBy(a => a.EngineId, StringComparer.Ordinal).ThenBy(a => a.Timestamp).ToList());

        return new DetectionResult(byDetector, AnomalyMerger.Merge(byDetector.Values.SelectMany(a => a)));
    }
}
