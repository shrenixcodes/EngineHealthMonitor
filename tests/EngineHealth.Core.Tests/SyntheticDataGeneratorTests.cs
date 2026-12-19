using EngineHealth.Core.Data;
using EngineHealth.Core.Models;

namespace EngineHealth.Core.Tests;

public class SyntheticDataGeneratorTests
{
    private static readonly GeneratorOptions Small = new() { EngineCount = 5, Days = 4, Seed = 11 };

    [Fact]
    public void SameSeed_ProducesIdenticalOutput()
    {
        var a = SyntheticDataGenerator.Generate(Small);
        var b = SyntheticDataGenerator.Generate(Small);

        Assert.Equal(a.Faults, b.Faults);
        Assert.Equal(a.Readings, b.Readings);
    }

    [Fact]
    public void DifferentSeed_ProducesDifferentOutput()
    {
        var a = SyntheticDataGenerator.Generate(Small);
        var b = SyntheticDataGenerator.Generate(Small with { Seed = 12 });

        Assert.NotEqual(a.Readings[100], b.Readings[100]);
    }

    [Fact]
    public void Generates_OneReadingPerMinutePerEngine()
    {
        var data = SyntheticDataGenerator.Generate(Small);

        Assert.Equal(5 * 4 * 24 * 60, data.Readings.Count);
        var gen01 = data.Readings.Where(r => r.EngineId == "GEN-01").ToList();
        Assert.All(gen01.Zip(gen01.Skip(1)), p => Assert.Equal(TimeSpan.FromMinutes(1), p.Second.Timestamp - p.First.Timestamp));
    }

    [Fact]
    public void DefaultPlan_InjectsEveryFaultType()
    {
        var data = SyntheticDataGenerator.Generate(Small);
        var labels = data.Readings.Select(r => r.FaultLabel).ToHashSet();

        Assert.Equal(Enum.GetValues<FaultType>().ToHashSet(), labels);
    }

    [Fact]
    public void HigherLoad_RaisesExhaustTempAndFuelRate()
    {
        var healthy = SyntheticDataGenerator.Generate(Small).Readings
            .Where(r => r.EngineId == "GEN-01" && r.FaultLabel == FaultType.None)
            .ToList();
        var low = healthy.Where(r => r.LoadPercent < 45).ToList();
        var high = healthy.Where(r => r.LoadPercent > 75).ToList();

        Assert.True(high.Average(r => r.ExhaustGasTempC) > low.Average(r => r.ExhaustGasTempC) + 50);
        Assert.True(high.Average(r => r.FuelRateLph) > low.Average(r => r.FuelRateLph) + 50);
    }

    [Fact]
    public void OilPumpWear_LowersOilPressureOverTime()
    {
        var onset = new DateTime(2025, 3, 4);
        var options = new GeneratorOptions
        {
            EngineCount = 1,
            Days = 3,
            Faults = [new FaultInjection("GEN-01", FaultType.OilPumpWear, onset)],
        };
        var readings = SyntheticDataGenerator.Generate(options).Readings;

        var before = readings.Where(r => r.Timestamp < onset).Average(r => r.OilPressureBar);
        var lastHour = readings.TakeLast(60).Average(r => r.OilPressureBar);

        Assert.True(lastHour < before - 1.5, $"expected a clear pressure drop, got {before:F2} → {lastHour:F2}");
    }

    [Fact]
    public void ShortLog_PlannedOnsetsStayInsideTheLog()
    {
        var options = new GeneratorOptions { EngineCount = 5, Days = 1, Seed = 3 };
        var data = SyntheticDataGenerator.Generate(options);

        var degradation = data.Faults.Where(f => f.Type != FaultType.SensorGlitch).ToList();
        Assert.NotEmpty(degradation);
        Assert.All(degradation, f => Assert.True(f.Onset >= options.Start.AddHours(6)));
    }

    private static void AssertRejected(string expected, params FaultInjection[] faults)
    {
        var ex = Assert.Throws<ArgumentException>(() =>
            SyntheticDataGenerator.Generate(new GeneratorOptions { EngineCount = 2, Days = 2, Faults = faults }));
        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public void ExplicitFaults_AreValidatedUpFront()
    {
        var start = new GeneratorOptions().Start;

        AssertRejected("more than one degradation", new FaultInjection("GEN-01", FaultType.CoolantLeak, start.AddHours(5)), new FaultInjection("GEN-01", FaultType.BearingWear, start.AddHours(9)));
        AssertRejected("GlitchSensor", new FaultInjection("GEN-01", FaultType.SensorGlitch, start.AddHours(5)));
        AssertRejected("whole minute", new FaultInjection("GEN-01", FaultType.CoolantLeak, start.AddHours(5).AddSeconds(30)));
        AssertRejected("whole minute", new FaultInjection("GEN-01", FaultType.CoolantLeak, start.AddDays(-1)));
        AssertRejected("whole minute", new FaultInjection("GEN-01", FaultType.CoolantLeak, start.AddDays(2)));
        AssertRejected("unknown engine", new FaultInjection("GEN-03", FaultType.CoolantLeak, start.AddHours(5)));
    }

    [Fact]
    public void Stream_WritesSameCsvAsGenerate()
    {
        var generated = new StringWriter();
        SensorCsv.Write(generated, SyntheticDataGenerator.Generate(Small).Readings);

        var stream = SyntheticDataGenerator.Stream(Small);
        var streamed = new StringWriter();
        SensorCsv.Write(streamed, stream.Readings);

        Assert.Equal(generated.ToString(), streamed.ToString());
        Assert.Equal(SyntheticDataGenerator.Generate(Small).Faults, stream.Faults);
    }

    [Fact]
    public void Stream_CanBeEnumeratedTwice()
    {
        var stream = SyntheticDataGenerator.Stream(Small with { EngineCount = 1, Days = 1 });

        Assert.Equal(stream.Readings.Take(50), stream.Readings.Take(50));
    }
}
