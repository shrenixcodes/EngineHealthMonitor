using EngineHealth.Core.Configuration;
using EngineHealth.Core.Models;

namespace EngineHealth.Core.Tests;

internal static class TestData
{
    public static string RulesDirectory => Path.Combine(AppContext.BaseDirectory, "rules");

    public static SensorLimits Limits { get; } = SensorLimits.Load(Path.Combine(RulesDirectory, "sensor-limits.json"));

    public static SensorSeries Series(Sensor sensor, params double[] values)
    {
        var start = new DateTime(2025, 1, 1);
        return new SensorSeries("GEN-01", sensor, values.Select((_, i) => start.AddMinutes(i)).ToArray(), values);
    }

    /// <summary>Deterministic pseudo-noise around a mean, so tests don't depend on a random source.</summary>
    public static double[] Noisy(int count, double mean, double amplitude) =>
        Enumerable.Range(0, count).Select(i => mean + amplitude * Math.Sin(i * 1.7) * Math.Cos(i * 0.31)).ToArray();
}
