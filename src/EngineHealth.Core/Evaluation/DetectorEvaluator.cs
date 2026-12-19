using EngineHealth.Core.Models;

namespace EngineHealth.Core.Evaluation;

public sealed record FaultEvaluation(FaultType Fault, int Episodes, int Detected, TimeSpan? MeanTimeToDetection)
{
    public double DetectionRate => Episodes == 0 ? 0 : (double)Detected / Episodes;
}

public sealed record DetectorEvaluation(
    string DetectorName,
    IReadOnlyList<FaultEvaluation> Faults,
    int FalseAlarmMinutes,
    int NormalMinutes)
{
    /// <summary>Share of healthy engine-minutes that raised at least one alarm.</summary>
    public double FalsePositiveRate => NormalMinutes == 0 ? 0 : (double)FalseAlarmMinutes / NormalMinutes;

    public double OverallDetectionRate =>
        Faults.Sum(f => f.Episodes) is var total and > 0 ? (double)Faults.Sum(f => f.Detected) / total : 0;
}

public sealed record EvaluationReport(IReadOnlyList<DetectorEvaluation> Detectors, Severity AlarmSeverity)
{
    public bool HasLabels => Detectors.Any(d => d.Faults.Any(f => f.Episodes > 0));
}

/// <summary>
/// Scores detectors against the generator's FaultLabel ground truth. A fault episode counts as detected
/// when an alarm (at or above <see cref="EvaluationReport.AlarmSeverity"/>) fires on one of the sensors
/// that fault actually affects, while the episode is running.
/// </summary>
public static class DetectorEvaluator
{
    public const string CombinedName = "Combined";

    private static readonly TimeSpan MinSamplingInterval = TimeSpan.FromMinutes(1);

    public static IReadOnlyList<Sensor> AffectedSensors(FaultType fault) => fault switch
    {
        FaultType.CoolantLeak => [Sensor.CoolantTempC],
        FaultType.OilPumpWear => [Sensor.OilPressureBar, Sensor.OilTempC],
        FaultType.BearingWear => [Sensor.VibrationMmS],
        FaultType.InjectorFault => [Sensor.ExhaustGasTempC, Sensor.FuelRateLph],
        FaultType.SensorGlitch => Sensors.Monitored,
        _ => [],
    };

    public static EvaluationReport Evaluate(
        IReadOnlyList<SensorReading> readings,
        IReadOnlyDictionary<string, IReadOnlyList<Anomaly>> anomaliesByDetector,
        Severity alarmSeverity = Severity.Warning) =>
        Evaluate(EngineLog.GroupByEngine(readings), anomaliesByDetector, alarmSeverity);

    /// <summary>Same as the flat overload, for readings already split into time-ordered lists per engine.</summary>
    public static EvaluationReport Evaluate(
        IReadOnlyDictionary<string, IReadOnlyList<SensorReading>> engines,
        IReadOnlyDictionary<string, IReadOnlyList<Anomaly>> anomaliesByDetector,
        Severity alarmSeverity = Severity.Warning)
    {
        var intervals = engines.ToDictionary(e => e.Key, e => SamplingInterval(e.Value));
        var episodes = engines.SelectMany(e => FindEpisodes(e.Key, e.Value, intervals[e.Key])).ToList();
        var normalMinutes = engines.Values.Sum(CountNormalMinutes);
        var faultTypes = Enum.GetValues<FaultType>().Where(f => f != FaultType.None);

        var results = anomaliesByDetector.Select(pair =>
        {
            var alarms = pair.Value.Where(a => a.Severity >= alarmSeverity).ToList();
            var alarmsByEngine = alarms
                .GroupBy(a => a.EngineId)
                .ToDictionary(g => g.Key, g => g.OrderBy(a => a.Timestamp).ToList());

            // Only alarms on an existing, healthy reading are false alarms; several in one minute count once.
            var falseAlarmMinutes = alarms
                .Select(a => (a.EngineId, a.Timestamp))
                .Distinct()
                .Count(key => engines.TryGetValue(key.EngineId, out var list) && LabelAt(list, key.Timestamp) == FaultType.None);

            var perFault = faultTypes.Select(fault =>
            {
                var delays = new List<TimeSpan>();
                var faultEpisodes = episodes.Where(e => e.Fault == fault).ToList();
                foreach (var episode in faultEpisodes)
                {
                    if (FirstDetection(episode, alarmsByEngine.GetValueOrDefault(episode.EngineId), intervals[episode.EngineId]) is { } delay)
                    {
                        delays.Add(delay);
                    }
                }

                TimeSpan? meanDelay = delays.Count > 0 ? TimeSpan.FromTicks((long)delays.Average(d => d.Ticks)) : null;
                return new FaultEvaluation(fault, faultEpisodes.Count, delays.Count, meanDelay);
            }).ToList();

            return new DetectorEvaluation(pair.Key, perFault, falseAlarmMinutes, normalMinutes);
        }).ToList();

        return new EvaluationReport(results, alarmSeverity);
    }

    private static TimeSpan? FirstDetection(FaultEpisode episode, List<Anomaly>? alarms, TimeSpan interval)
    {
        if (alarms is null)
        {
            return null;
        }

        var sensors = AffectedSensors(episode.Fault);
        // A glitch lasts one sample; allow one sample either side for detectors that react a step late.
        var (from, to) = episode.Fault == FaultType.SensorGlitch
            ? (episode.Start - interval, episode.End + interval)
            : (episode.Start, episode.End);

        var first = alarms.FirstOrDefault(a => a.Timestamp >= from && a.Timestamp <= to && sensors.Contains(a.Sensor));
        return first is null ? null : first.Timestamp > episode.Start ? first.Timestamp - episode.Start : TimeSpan.Zero;
    }

    /// <summary>Median gap between distinct consecutive timestamps, never below one minute.</summary>
    private static TimeSpan SamplingInterval(IReadOnlyList<SensorReading> sorted)
    {
        var gaps = new List<TimeSpan>();
        for (var i = 1; i < sorted.Count; i++)
        {
            if (sorted[i].Timestamp > sorted[i - 1].Timestamp)
            {
                gaps.Add(sorted[i].Timestamp - sorted[i - 1].Timestamp);
            }
        }

        if (gaps.Count == 0)
        {
            return MinSamplingInterval;
        }

        gaps.Sort();
        var median = gaps[gaps.Count / 2];
        return median < MinSamplingInterval ? MinSamplingInterval : median;
    }

    // Duplicate (engine, timestamp) rows count once, using the last row's label.
    private static int CountNormalMinutes(IReadOnlyList<SensorReading> sorted)
    {
        var count = 0;
        for (var i = 0; i < sorted.Count; i++)
        {
            var isLastOfTimestamp = i == sorted.Count - 1 || sorted[i + 1].Timestamp != sorted[i].Timestamp;
            if (isLastOfTimestamp && sorted[i].FaultLabel == FaultType.None)
            {
                count++;
            }
        }

        return count;
    }

    // Label of the reading at exactly this time (last one if duplicated), or null when there is none.
    private static FaultType? LabelAt(IReadOnlyList<SensorReading> sorted, DateTime time)
    {
        var index = EngineLog.FirstIndexAfter(sorted, time) - 1;
        return index >= 0 && sorted[index].Timestamp == time ? sorted[index].FaultLabel : null;
    }

    /// <summary>Contiguous runs of the same non-None label on one engine.</summary>
    public static IReadOnlyList<FaultEpisode> FindEpisodes(IReadOnlyList<SensorReading> readings) =>
        EngineLog.GroupByEngine(readings)
            .SelectMany(e => FindEpisodes(e.Key, e.Value, SamplingInterval(e.Value)))
            .ToList();

    private static List<FaultEpisode> FindEpisodes(string engineId, IReadOnlyList<SensorReading> sorted, TimeSpan interval)
    {
        // A run continues across gaps of up to two sampling intervals.
        var maxGap = 2 * interval;
        var episodes = new List<FaultEpisode>();
        FaultEpisode? current = null;
        foreach (var r in sorted)
        {
            if (current is not null && r.FaultLabel == current.Fault && r.Timestamp - current.End <= maxGap)
            {
                current = current with { End = r.Timestamp };
                continue;
            }

            if (current is not null)
            {
                episodes.Add(current);
                current = null;
            }

            if (r.FaultLabel != FaultType.None)
            {
                current = new FaultEpisode(engineId, r.FaultLabel, r.Timestamp, r.Timestamp);
            }
        }

        if (current is not null)
        {
            episodes.Add(current);
        }

        return episodes;
    }
}

public sealed record FaultEpisode(string EngineId, FaultType Fault, DateTime Start, DateTime End);
