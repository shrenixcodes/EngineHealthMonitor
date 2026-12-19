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
        Severity alarmSeverity = Severity.Warning)
    {
        var episodes = FindEpisodes(readings);
        var intervals = SamplingIntervals(readings);
        var labelAt = new Dictionary<(string, DateTime), FaultType>(readings.Count);
        foreach (var r in readings)
        {
            labelAt[(r.EngineId, r.Timestamp)] = r.FaultLabel;
        }

        // Duplicate (engine, timestamp) rows must not count twice.
        var normalMinutes = labelAt.Count(pair => pair.Value == FaultType.None);
        var faultTypes = Enum.GetValues<FaultType>().Where(f => f != FaultType.None);

        var results = anomaliesByDetector.Select(pair =>
        {
            var alarms = pair.Value.Where(a => a.Severity >= alarmSeverity).ToList();
            var alarmsByEngine = alarms
                .GroupBy(a => a.EngineId)
                .ToDictionary(g => g.Key, g => g.OrderBy(a => a.Timestamp).ToList());

            var falseAlarmMinutes = alarms
                .Select(a => (a.EngineId, a.Timestamp))
                .Distinct()
                .Count(key => labelAt.TryGetValue(key, out var label) && label == FaultType.None);

            var perFault = faultTypes.Select(fault =>
            {
                var delays = new List<TimeSpan>();
                var faultEpisodes = episodes.Where(e => e.Fault == fault).ToList();
                foreach (var episode in faultEpisodes)
                {
                    if (FirstDetection(episode, alarmsByEngine.GetValueOrDefault(episode.EngineId), intervals.GetValueOrDefault(episode.EngineId, MinSamplingInterval)) is { } delay)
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

    /// <summary>Median gap between consecutive timestamps per engine, never below one minute.</summary>
    private static Dictionary<string, TimeSpan> SamplingIntervals(IReadOnlyList<SensorReading> readings)
    {
        var result = new Dictionary<string, TimeSpan>();
        foreach (var engine in readings.GroupBy(r => r.EngineId))
        {
            var times = engine.Select(r => r.Timestamp).Distinct().Order().ToList();
            var gaps = times.Zip(times.Skip(1), (a, b) => b - a).Order().ToList();
            var median = gaps.Count == 0 ? MinSamplingInterval : gaps[gaps.Count / 2];
            result[engine.Key] = median < MinSamplingInterval ? MinSamplingInterval : median;
        }

        return result;
    }

    /// <summary>Contiguous runs of the same non-None label on one engine.</summary>
    public static IReadOnlyList<FaultEpisode> FindEpisodes(IReadOnlyList<SensorReading> readings)
    {
        var episodes = new List<FaultEpisode>();
        var intervals = SamplingIntervals(readings);
        foreach (var engine in readings.GroupBy(r => r.EngineId))
        {
            var maxGap = 2 * intervals.GetValueOrDefault(engine.Key, MinSamplingInterval);
            FaultEpisode? current = null;
            foreach (var r in engine.OrderBy(r => r.Timestamp))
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
                    current = new FaultEpisode(engine.Key, r.FaultLabel, r.Timestamp, r.Timestamp);
                }
            }

            if (current is not null)
            {
                episodes.Add(current);
            }
        }

        return episodes;
    }
}

public sealed record FaultEpisode(string EngineId, FaultType Fault, DateTime Start, DateTime End);
