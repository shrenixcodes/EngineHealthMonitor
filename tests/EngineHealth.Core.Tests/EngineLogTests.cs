using EngineHealth.Core.Models;

namespace EngineHealth.Core.Tests;

public class EngineLogTests
{
    private static SensorReading Reading(string engine, int minute, double coolant = 80) => new()
    {
        Timestamp = new DateTime(2025, 1, 1).AddMinutes(minute),
        EngineId = engine,
        CoolantTempC = coolant,
    };

    [Fact]
    public void GroupByEngine_SortsOnlyWhenNeededAndKeepsDuplicateOrder()
    {
        var engines = EngineLog.GroupByEngine(
        [
            Reading("B", 5), Reading("A", 3, coolant: 1), Reading("A", 1), Reading("A", 3, coolant: 2), Reading("B", 6),
        ]);

        Assert.Equal(["A", "B"], engines.Keys);
        Assert.Equal([1, 3, 3], engines["A"].Select(r => (int)(r.Timestamp - new DateTime(2025, 1, 1)).TotalMinutes));
        Assert.Equal([1.0, 2.0], engines["A"].Where(r => r.Timestamp.Minute == 3).Select(r => r.CoolantTempC));
        Assert.Equal(2, engines["B"].Count);
    }

    [Fact]
    public void ReadingValues_AreStoredAsFloat()
    {
        var reading = Reading("A", 0, coolant: 84.123456789);

        Assert.Equal(84.123456789, reading.CoolantTempC, 1e-4);
        Assert.Equal(reading, reading with { });
    }
}
