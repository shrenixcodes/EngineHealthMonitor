using EngineHealth.Core.Models;

namespace EngineHealth.Core.Rules;

/// <summary>A matched rule plus the observations that made it match, in plain words.</summary>
public sealed record Diagnosis(TroubleshootingRule Rule, IReadOnlyList<string> Evidence);

public sealed class RuleEngine(RuleSet rules, double minTrendRSquared = 0.5)
{
    public IReadOnlyList<Diagnosis> Evaluate(IReadOnlyDictionary<Sensor, SensorObservation> observations)
    {
        var diagnoses = new List<Diagnosis>();
        foreach (var rule in rules.Rules)
        {
            var evidence = new List<string>();
            var matched = rule.Conditions.All(condition =>
            {
                var candidates = condition.Sensor is { } sensor
                    ? observations.TryGetValue(sensor, out var o) ? [o] : []
                    : Sensors.Monitored.Where(observations.ContainsKey).Select(s => observations[s]).ToList();

                var hits = candidates.Where(o => o.Satisfies(condition.Direction, minTrendRSquared)).ToList();
                evidence.AddRange(hits.Select(o => Describe(o, condition.Direction)));
                return hits.Count > 0;
            });

            if (matched)
            {
                diagnoses.Add(new Diagnosis(rule, evidence));
            }
        }

        return diagnoses.OrderByDescending(d => d.Rule.Severity).ThenBy(d => d.Rule.Id, StringComparer.Ordinal).ToList();
    }

    private static string Describe(SensorObservation o, Direction direction)
    {
        var name = o.Sensor.DisplayName();
        var unit = o.Sensor.Unit();
        return direction switch
        {
            Direction.High or Direction.Low or Direction.Normal =>
                $"{name} {direction.ToString().ToLowerInvariant()} at {o.CurrentValue:0.##} {unit}",
            Direction.Rising or Direction.Falling =>
                $"{name} {direction.ToString().ToLowerInvariant()} {o.Trend!.SlopePerHour:+0.###;-0.###} {unit}/h (R² {o.Trend.RSquared:0.00})",
            Direction.Spike => $"{name}: {o.RecentSpikes} spikes in the last 24 h",
            Direction.IsolatedSpike => $"{name}: isolated spike at {o.IsolatedSpikes[0].Timestamp:yyyy-MM-dd HH:mm} " +
                                       $"({o.IsolatedSpikes[0].Value:0.##} {unit})" +
                                       (o.IsolatedSpikes.Count > 1 ? $" and {o.IsolatedSpikes.Count - 1} more" : ""),
            _ => name,
        };
    }
}
