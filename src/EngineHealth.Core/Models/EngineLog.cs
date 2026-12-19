namespace EngineHealth.Core.Models;

public static class EngineLog
{
    /// <summary>Splits a mixed log into one time-ordered list per engine, keyed by engine id (ordinal order).</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<SensorReading>> GroupByEngine(IEnumerable<SensorReading> readings)
    {
        var lists = new Dictionary<string, List<SensorReading>>(StringComparer.Ordinal);
        foreach (var r in readings)
        {
            if (!lists.TryGetValue(r.EngineId, out var list))
            {
                lists[r.EngineId] = list = [];
            }

            list.Add(r);
        }

        return Finish(lists);
    }

    /// <summary>Sorts each list by time only when needed (stable, so duplicate timestamps keep their order) and orders engines by id.</summary>
    internal static IReadOnlyDictionary<string, IReadOnlyList<SensorReading>> Finish(Dictionary<string, List<SensorReading>> lists)
    {
        var result = new Dictionary<string, IReadOnlyList<SensorReading>>(lists.Count, StringComparer.Ordinal);
        foreach (var (id, list) in lists.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            result[id] = IsTimeOrdered(list) ? list : list.OrderBy(r => r.Timestamp).ToList();
        }

        return result;
    }

    private static bool IsTimeOrdered(List<SensorReading> list)
    {
        for (var i = 1; i < list.Count; i++)
        {
            if (list[i].Timestamp < list[i - 1].Timestamp)
            {
                return false;
            }
        }

        return true;
    }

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
