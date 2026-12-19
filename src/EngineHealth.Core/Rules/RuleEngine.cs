using System.Globalization;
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
        var inv = CultureInfo.InvariantCulture;
        return direction switch
        {
            Direction.High or Direction.Low or Direction.Normal =>
                string.Create(inv, $"{name} {direction.ToString().ToLowerInvariant()} at {o.CurrentValue:0.##} {unit}"),
            Direction.Rising or Direction.Falling =>
                string.Create(inv, $"{name} {direction.ToString().ToLowerInvariant()} {o.Trend!.SlopePerHour:+0.###;-0.###} {unit}/h (R² {o.Trend.RSquared:0.00})"),
            Direction.Spike => string.Create(inv, $"{name}: {o.RecentSpikes} spikes in the last 24 h"),
            Direction.IsolatedSpike => DescribeIsolated(o, name, unit),
            _ => name,
        };
    }

    // Latest spike first: that is the one an operator can still go and inspect.
    private static string DescribeIsolated(SensorObservation o, string name, string unit)
    {
        var latest = o.IsolatedSpikes.MaxBy(s => s.Timestamp)!;
        return string.Create(CultureInfo.InvariantCulture,
            $"{name}: isolated spike at {latest.Timestamp:yyyy-MM-dd HH:mm} ({latest.Value:0.##} {unit})")
            + (o.IsolatedSpikes.Count > 1 ? $" and {o.IsolatedSpikes.Count - 1} more" : "");
    }
}
