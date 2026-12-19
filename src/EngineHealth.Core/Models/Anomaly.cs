namespace EngineHealth.Core.Models;

public enum Severity
{
    Info,
    Warning,
    Critical,
}

/// <summary>A single flagged reading. <see cref="DetectorName"/> lists every detector that agreed.</summary>
public sealed record Anomaly(
    string EngineId,
    Sensor Sensor,
    DateTime Timestamp,
    double Value,
    Severity Severity,
    string DetectorName,
    double Score);

/// <summary>One sensor channel of one engine, as parallel arrays sorted by time.</summary>
public sealed record SensorSeries(string EngineId, Sensor Sensor, DateTime[] Times, double[] Values)
{
    public int Count => Values.Length;

    public static SensorSeries From(string engineId, Sensor sensor, IReadOnlyList<SensorReading> readings)
    {
        var times = new DateTime[readings.Count];
        var values = new double[readings.Count];
        for (var i = 0; i < times.Length; i++)
        {
            var r = readings[i];
            times[i] = r.Timestamp;
            values[i] = r.ValueOf(sensor);
        }

        return new SensorSeries(engineId, sensor, times, values);
    }
}
