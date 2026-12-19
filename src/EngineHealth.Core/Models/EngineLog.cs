namespace EngineHealth.Core.Models;

public static class EngineLog
{
    /// <summary>Splits a mixed log into one time-ordered list per engine, keyed by engine id.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<SensorReading>> GroupByEngine(IEnumerable<SensorReading> readings) =>
        readings
            .GroupBy(r => r.EngineId)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<SensorReading>)g.OrderBy(r => r.Timestamp).ToList());
}
