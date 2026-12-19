using EngineHealth.Core.Models;

namespace EngineHealth.Core.Data;

public sealed record GeneratorOptions
{
    public int EngineCount { get; init; } = 5;
    public int Days { get; init; } = 14;
    public int Seed { get; init; } = 42;

    // Fixed start date (not DateTime.Now) so the same seed always produces the same file.
    public DateTime Start { get; init; } = new(2025, 3, 3, 0, 0, 0);
    public int GlitchesPerEngine { get; init; } = 3;

    /// <summary>Explicit fault plan. When null, a plan is drawn from the seed.</summary>
    public IReadOnlyList<FaultInjection>? Faults { get; init; }
}

/// <summary>
/// A fault injected into one engine. Degradation faults run from <see cref="Onset"/> to the end
/// of the log; a <see cref="FaultType.SensorGlitch"/> affects only the single minute at Onset.
/// </summary>
public sealed record FaultInjection(string EngineId, FaultType Type, DateTime Onset, double Rate = 1.0, Sensor? GlitchSensor = null);

public sealed record GeneratedData(IReadOnlyList<SensorReading> Readings, IReadOnlyList<FaultInjection> Faults);

/// <summary>The fault plan plus a lazy, re-enumerable sequence of readings.</summary>
public sealed record GeneratorStream(IReadOnlyList<FaultInjection> Faults, IEnumerable<SensorReading> Readings);

/// <summary>
/// Produces minute-by-minute genset logs with a daily load cycle, load-correlated sensors,
/// and realistic fault signatures. Same options + seed → identical output.
/// </summary>
public static class SyntheticDataGenerator
{
    private static readonly FaultType[] DegradationFaults =
        [FaultType.CoolantLeak, FaultType.OilPumpWear, FaultType.BearingWear, FaultType.InjectorFault];

    public static string EngineIdFor(int index) => $"GEN-{index + 1:00}";

    public static GeneratedData Generate(GeneratorOptions options)
    {
        var stream = Stream(options);
        var readings = new List<SensorReading>(options.Days * 24 * 60 * options.EngineCount);
        readings.AddRange(stream.Readings);
        return new GeneratedData(readings, stream.Faults);
    }

    /// <summary>
    /// Same data as <see cref="Generate"/>, produced lazily one reading at a time so a large fleet
    /// can be written straight to CSV without holding it in memory. Enumerate <c>Readings</c> as often as needed.
    /// </summary>
    public static GeneratorStream Stream(GeneratorOptions options)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(options.EngineCount, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.Days, 1);

        var faults = options.Faults ?? PlanFaults(options);
        if (options.Faults is not null)
        {
            ValidateFaults(options, faults);
        }

        return new GeneratorStream(faults, StreamReadings(options, faults));
    }

    private static IEnumerable<SensorReading> StreamReadings(GeneratorOptions options, IReadOnlyList<FaultInjection> faults)
    {
        var minutes = options.Days * 24 * 60;
        for (var e = 0; e < options.EngineCount; e++)
        {
            var engineId = EngineIdFor(e);
            var engineFaults = faults.Where(f => f.EngineId == engineId).ToList();
            foreach (var reading in GenerateEngine(engineId, options.Seed * 1_000 + e, options.Start, minutes, engineFaults))
            {
                yield return reading;
            }
        }
    }

    private static List<FaultInjection> PlanFaults(GeneratorOptions options)
    {
        var rng = new Random(options.Seed);
        var end = options.Start.AddDays(options.Days);
        var order = DegradationFaults.OrderBy(_ => rng.Next()).ToArray();
        var plan = new List<FaultInjection>();

        for (var e = 0; e < options.EngineCount; e++)
        {
            var engineId = EngineIdFor(e);
            DateTime? onset = null;

            // The first engine stays healthy as a reference; the rest each develop one fault
            // 36–60 h before the end of the log, so there is both history and a visible trend.
            if (e > 0)
            {
                var hoursBeforeEnd = 36 + rng.NextDouble() * 24;
                // On short logs 36–60 h can reach back past Start; keep the first quarter fault-free.
                var earliest = options.Start.AddMinutes(Math.Round((end - options.Start).TotalMinutes * 0.25));
                onset = end.AddMinutes(-Math.Round(hoursBeforeEnd * 60));
                if (onset < earliest)
                {
                    onset = earliest;
                }

                var rate = 0.85 + rng.NextDouble() * 0.3;
                plan.Add(new FaultInjection(engineId, order[(e - 1) % order.Length], onset.Value, rate));
            }

            // Glitches land before any degradation so each minute has a single clear label.
            var glitchWindowEnd = onset?.AddHours(-1) ?? end;
            var glitchWindowMinutes = (int)(glitchWindowEnd - options.Start).TotalMinutes - 120;
            for (var g = 0; g < options.GlitchesPerEngine && glitchWindowMinutes > 0; g++)
            {
                var at = options.Start.AddMinutes(120 + rng.Next(glitchWindowMinutes));
                var sensor = Sensors.Monitored[rng.Next(Sensors.Monitored.Count)];
                plan.Add(new FaultInjection(engineId, FaultType.SensorGlitch, at, GlitchSensor: sensor));
            }
        }

        return plan;
    }

    private static void ValidateFaults(GeneratorOptions options, IReadOnlyList<FaultInjection> faults)
    {
        var end = options.Start.AddDays(options.Days);
        var knownEngines = Enumerable.Range(0, options.EngineCount).Select(EngineIdFor).ToHashSet();

        foreach (var fault in faults)
        {
            if (!knownEngines.Contains(fault.EngineId))
            {
                throw new ArgumentException(
                    $"Fault refers to unknown engine '{fault.EngineId}'; expected {EngineIdFor(0)} to {EngineIdFor(options.EngineCount - 1)}.", nameof(options));
            }

            if (fault.Onset.Ticks % TimeSpan.TicksPerMinute != 0 || fault.Onset < options.Start || fault.Onset >= end)
            {
                throw new ArgumentException(
                    $"Onset {fault.Onset:s} of the {fault.Type} fault on {fault.EngineId} must fall on a whole minute within [{options.Start:s}, {end:s}).", nameof(options));
            }

            if (fault.Type == FaultType.SensorGlitch && fault.GlitchSensor is null)
            {
                throw new ArgumentException($"The SensorGlitch fault on {fault.EngineId} needs a GlitchSensor.", nameof(options));
            }
        }

        var doubled = faults
            .Where(f => f.Type != FaultType.SensorGlitch)
            .GroupBy(f => f.EngineId)
            .FirstOrDefault(g => g.Count() > 1);
        if (doubled is not null)
        {
            throw new ArgumentException($"Engine {doubled.Key} has more than one degradation fault; only one is supported per engine.", nameof(options));
        }
    }

    private static IEnumerable<SensorReading> GenerateEngine(
        string engineId, int seed, DateTime start, int minutes, List<FaultInjection> faults)
    {
        var rng = new Random(seed);

        // Small per-engine differences so the fleet doesn't look cloned.
        var loadMean = 55 + rng.NextDouble() * 12;
        var loadPhaseHours = rng.NextDouble() * 4 - 2;
        var coolantOffset = Gaussian(rng, 0, 0.8);
        var egtOffset = Gaussian(rng, 0, 8);
        var oilPressureOffset = Gaussian(rng, 0, 0.1);
        var vibrationBase = 1.8 + rng.NextDouble() * 0.7;

        var degradation = faults.FirstOrDefault(f => f.Type != FaultType.SensorGlitch);
        var glitches = faults
            .Where(f => f.Type == FaultType.SensorGlitch)
            .GroupBy(f => f.Onset)
            .ToDictionary(g => g.Key, g => g.First());

        double loadNoise = 0;
        double thermalLoad = loadMean;

        for (var m = 0; m < minutes; m++)
        {
            var t = start.AddMinutes(m);
            var hourOfDay = t.TimeOfDay.TotalHours;

            // Daily duty cycle peaking in the afternoon, plus slow AR(1) wander and jitter.
            loadNoise = 0.98 * loadNoise + Gaussian(rng, 0, 0.8);
            var dailyCycle = 22 * Math.Sin(2 * Math.PI * (hourOfDay - 8 - loadPhaseHours) / 24);
            var load = Math.Clamp(loadMean + dailyCycle + loadNoise + Gaussian(rng, 0, 1), 15, 100);

            // Temperatures follow load with a ~30 minute thermal lag.
            thermalLoad += (load - thermalLoad) * 0.03;

            var rpm = 1500 - 0.04 * (load - 50) + Gaussian(rng, 0, 2.5);
            var coolant = 76 + 0.13 * thermalLoad + coolantOffset + Gaussian(rng, 0, 0.35);
            var oilTemp = 84 + 0.14 * thermalLoad + Gaussian(rng, 0, 0.35);
            var egt = 300 + 2.9 * load + egtOffset + Gaussian(rng, 0, 5);
            var vibration = vibrationBase + 0.008 * load + Gaussian(rng, 0, 0.12);
            var fuel = 12 + 2.35 * load + Gaussian(rng, 0, 1.5);

            var label = FaultType.None;
            if (degradation is not null && t >= degradation.Onset)
            {
                label = degradation.Type;
                var h = (t - degradation.Onset).TotalHours;
                var r = degradation.Rate;
                switch (degradation.Type)
                {
                    case FaultType.CoolantLeak:
                        coolant += 0.45 * r * h;
                        break;
                    case FaultType.OilPumpWear:
                        oilTemp += 0.12 * r * h;
                        break;
                    case FaultType.BearingWear:
                        vibration += 0.12 * r * h;
                        if (rng.NextDouble() < Math.Min(0.05, 0.002 + 0.0004 * r * h))
                        {
                            vibration += Math.Abs(Gaussian(rng, 0, 1 + 0.1 * h));
                        }
                        break;
                    case FaultType.InjectorFault:
                        fuel *= 1 + Math.Min(0.25, 0.004 * r * h);
                        egt += 0.6 * r * h;
                        if (rng.NextDouble() < 0.02)
                        {
                            egt += 60 + rng.NextDouble() * 70;
                        }
                        break;
                }
            }

            // Oil gets thinner as it heats up, so pressure tracks oil temperature.
            var oilPressure = 4.6 + oilPressureOffset - 0.012 * (oilTemp - 90) + Gaussian(rng, 0, 0.05);
            if (degradation is { Type: FaultType.OilPumpWear } && t >= degradation.Onset)
            {
                oilPressure -= 0.055 * degradation.Rate * (t - degradation.Onset).TotalHours;
            }

            var reading = new SensorReading
            {
                Timestamp = t,
                EngineId = engineId,
                Rpm = rpm,
                LoadPercent = load,
                CoolantTempC = coolant,
                OilPressureBar = Math.Max(0, oilPressure),
                OilTempC = oilTemp,
                ExhaustGasTempC = egt,
                VibrationMmS = Math.Max(0, vibration),
                FuelRateLph = fuel,
                FaultLabel = label,
            };

            if (glitches.TryGetValue(t, out var glitch) && glitch.GlitchSensor is { } sensor)
            {
                // A faulty connector reads either far too high or close to zero for one sample.
                var factor = rng.NextDouble() < 0.5 ? 1.5 + rng.NextDouble() * 0.5 : 0.1 + rng.NextDouble() * 0.3;
                reading = WithValue(reading, sensor, reading.ValueOf(sensor) * factor) with { FaultLabel = FaultType.SensorGlitch };
            }

            yield return reading;
        }
    }

    private static SensorReading WithValue(SensorReading r, Sensor sensor, double value) => sensor switch
    {
        Sensor.CoolantTempC => r with { CoolantTempC = value },
        Sensor.OilPressureBar => r with { OilPressureBar = value },
        Sensor.OilTempC => r with { OilTempC = value },
        Sensor.ExhaustGasTempC => r with { ExhaustGasTempC = value },
        Sensor.VibrationMmS => r with { VibrationMmS = value },
        Sensor.FuelRateLph => r with { FuelRateLph = value },
        Sensor.Rpm => r with { Rpm = value },
        Sensor.LoadPercent => r with { LoadPercent = value },
        _ => r,
    };

    // Box–Muller transform: System.Random only gives uniform values.
    private static double Gaussian(Random rng, double mean, double stdDev)
    {
        var u1 = 1.0 - rng.NextDouble();
        var u2 = rng.NextDouble();
        return mean + stdDev * Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
    }
}
