namespace EngineHealth.Core.Models;

public static class EngineLog
{
    /// <summary>Splits a mixed log into one time-ordered list per engine, keyed by engine id.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<SensorReading>> GroupByEngine(IEnumerable<SensorReading> readings) =>
        readings
            .GroupBy(r => r.EngineId)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<SensorReading>)g.OrderBy(r => r.Timestamp).ToList());

    /// <summary>Index of the first reading strictly after <paramref name="time"/> in a time-ordered list (Count if none).</summary>
    public static int FirstIndexAfter(IReadOnlyList<SensorReading> readings, DateTime time)
    {
        int low = 0, high = readings.Count;
        while (low < high)
        {
            var mid = low + (high - low) / 2;
            if (readings[mid].Timestamp > time)
            {
                high = mid;
            }
            else
            {
                low = mid + 1;
            }
        }

        return low;
    }
}
