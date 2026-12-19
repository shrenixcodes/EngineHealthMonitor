using EngineHealth.Core.Analysis;
using EngineHealth.Core.Configuration;
using EngineHealth.Core.Detection;
using EngineHealth.Core.Models;

namespace EngineHealth.Core.Rules;

/// <summary>What the rules engine knows about one sensor of one engine.</summary>
public sealed record SensorObservation(
    Sensor Sensor,
    double CurrentValue,
    Severity? LimitState,
    bool AboveNormal,
    bool BelowNormal,
    Trend? Trend,
    int RecentSpikes,
    IReadOnlyList<Anomaly> IsolatedSpikes);

public sealed record ObservationOptions
{
    public TimeSpan TrendWindow { get; init; } = TimeSpan.FromHours(24);

    /// <summary>
    /// A spike is isolated when no other alarm on the same sensor falls within this distance. Wide enough
    /// that intermittent fault spikes (a misfiring injector, a damaged bearing) never look isolated.
    /// </summary>
    public TimeSpan IsolationSameSensor { get; init; } = TimeSpan.FromHours(6);

    /// <summary>...and no other sensor alarms within this distance (a real fault usually moves several).</summary>
    public TimeSpan IsolationOtherSensors { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>Readings either side of a spike that must look normal ("neutral neighbours").</summary>
    public int NeighbourCount { get; init; } = 5;

    /// <summary>How far the spike must stand out from its neighbours' median, as a fraction of it.</summary>
    public double MinSpikeDeviation { get; init; } = 0.2;

    /// <summary>How close every neighbour must stay to that median, as a fraction of it.</summary>
    public double MaxNeighbourDeviation { get; init; } = 0.1;
}

public static class SensorObservations
{
    private const int CurrentValueSamples = 30;

    /// <summary>
    /// Summarises an engine for rule matching. Trends and repeated spikes look at the recent
    /// <see cref="ObservationOptions.TrendWindow"/>; isolated spikes are searched across the whole log,
    /// since a one-off glitch days ago is still worth a wiring check.
    /// </summary>
    public static IReadOnlyDictionary<Sensor, SensorObservation> Build(
        IReadOnlyList<SensorReading> readings,
        IReadOnlyList<Anomaly> engineAnomalies,
        SensorLimits limits,
        ObservationOptions? options = null)
    {
        options ??= new ObservationOptions();
        var result = new Dictionary<Sensor, SensorObservation>();
        if (readings.Count == 0)
        {
            return result;
        }

        var end = readings[^1].Timestamp;
        var recentStart = end - options.TrendWindow;
        var tail = readings.Skip(Math.Max(0, readings.Count - CurrentValueSamples)).ToList();
        var alarms = engineAnomalies.Where(a => a.Severity >= Severity.Warning).ToList();
        var indexByTime = new Dictionary<DateTime, int>(readings.Count);
        for (var i = 0; i < readings.Count; i++)
        {
            indexByTime[readings[i].Timestamp] = i;
        }

        foreach (var sensor in Sensors.All)
        {
            var current = Statistics.Median(tail.Select(r => r.ValueOf(sensor)));
            var limit = limits.For(sensor);
            var spikes = alarms.Where(a => a.Sensor == sensor && IsStatistical(a)).ToList();

            result[sensor] = new SensorObservation(
                sensor,
                current,
                limit.Classify(current),
                current >= (limit.WarningHigh ?? limit.CriticalHigh),
                current <= (limit.WarningLow ?? limit.CriticalLow),
                TrendAnalyzer.Fit(readings, sensor, options.TrendWindow),
                spikes.Count(a => a.Timestamp > recentStart),
                spikes.Where(s => HasNeutralNeighbours(s, readings, indexByTime, options) && IsIsolated(s, alarms, options)).ToList());
        }

        return result;
    }

    public static bool Satisfies(this SensorObservation o, Direction direction, double minRSquared = 0.5) => direction switch
    {
        Direction.High => !double.IsNaN(o.CurrentValue) && o.AboveNormal,
        Direction.Low => !double.IsNaN(o.CurrentValue) && o.BelowNormal,
        Direction.Normal => !double.IsNaN(o.CurrentValue) && !o.AboveNormal && !o.BelowNormal,
        Direction.Rising => o.Trend is { SlopePerHour: > 0 } t && t.RSquared >= minRSquared,
        Direction.Falling => o.Trend is { SlopePerHour: < 0 } t && t.RSquared >= minRSquared,
        Direction.Spike => o.RecentSpikes >= 3,
        Direction.IsolatedSpike => o.IsolatedSpikes.Count > 0,
        _ => false,
    };

    // Spikes come from the statistical detectors; a limit-only alarm is a level, not a spike.
    private static bool IsStatistical(Anomaly a) =>
        a.DetectorName.Contains(RollingZScoreDetector.DetectorName, StringComparison.Ordinal)
        || a.DetectorName.Contains(MlNetSpikeDetector.DetectorName, StringComparison.Ordinal);

    // A sensor glitch is one wild sample between ordinary ones; a statistical blip on a noisy signal is not.
    private static bool HasNeutralNeighbours(
        Anomaly spike, IReadOnlyList<SensorReading> readings, Dictionary<DateTime, int> indexByTime, ObservationOptions options)
    {
        if (!indexByTime.TryGetValue(spike.Timestamp, out var index))
        {
            return false;
        }

        // Spikes at the edges of the log have too little context to be judged isolated.
        const int MinNeighboursPerSide = 3;
        if (index < MinNeighboursPerSide || readings.Count - 1 - index < MinNeighboursPerSide)
        {
            return false;
        }

        var neighbours = new List<double>(options.NeighbourCount * 2);
        for (var i = Math.Max(0, index - options.NeighbourCount); i <= Math.Min(readings.Count - 1, index + options.NeighbourCount); i++)
        {
            if (i != index)
            {
                neighbours.Add(readings[i].ValueOf(spike.Sensor));
            }
        }

        var median = Statistics.Median(neighbours);
        var scale = Math.Abs(median);
        return neighbours.Count > 0
            && scale > 1e-9
            && Math.Abs(spike.Value - median) >= options.MinSpikeDeviation * scale
            && neighbours.All(v => Math.Abs(v - median) <= options.MaxNeighbourDeviation * scale);
    }

    private static bool IsIsolated(Anomaly spike, List<Anomaly> alarms, ObservationOptions options) =>
        !alarms.Any(other =>
            !ReferenceEquals(other, spike)
            && (other.Sensor == spike.Sensor
                ? (other.Timestamp - spike.Timestamp).Duration() <= options.IsolationSameSensor
                : (other.Timestamp - spike.Timestamp).Duration() <= options.IsolationOtherSensors));
}
