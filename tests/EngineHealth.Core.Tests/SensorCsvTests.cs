using EngineHealth.Core.Data;
using EngineHealth.Core.Models;

namespace EngineHealth.Core.Tests;

public class SensorCsvTests
{
    private const string Header =
        "Timestamp,EngineId,Rpm,LoadPercent,CoolantTempC,OilPressureBar,OilTempC,ExhaustGasTempC,VibrationMmS,FuelRateLph,FaultLabel";

    [Fact]
    public void RoundTrip_PreservesReadingsWithinWrittenPrecision()
    {
        var original = SyntheticDataGenerator.Generate(new GeneratorOptions { EngineCount = 2, Days = 1, Seed = 7 }).Readings;

        var buffer = new StringWriter();
        SensorCsv.Write(buffer, original);
        var parsed = SensorCsv.Read(new StringReader(buffer.ToString()));

        Assert.Equal(original.Count, parsed.Count);
        for (var i = 0; i < original.Count; i += 97)
        {
            Assert.Equal(original[i].Timestamp, parsed[i].Timestamp);
            Assert.Equal(original[i].EngineId, parsed[i].EngineId);
            Assert.Equal(original[i].FaultLabel, parsed[i].FaultLabel);
            Assert.Equal(original[i].CoolantTempC, parsed[i].CoolantTempC, 0.01);
            Assert.Equal(original[i].OilPressureBar, parsed[i].OilPressureBar, 0.001);
            Assert.Equal(original[i].ExhaustGasTempC, parsed[i].ExhaustGasTempC, 0.1);
        }
    }

    [Fact]
    public void Read_WithoutFaultLabelColumn_DefaultsToNone()
    {
        var csv = """
            Timestamp,EngineId,Rpm,LoadPercent,CoolantTempC,OilPressureBar,OilTempC,ExhaustGasTempC,VibrationMmS,FuelRateLph
            2025-03-03T00:00:00,GEN-01,1500,60,84,4.5,92,474,2.5,153
            """;

        var reading = Assert.Single(SensorCsv.Read(new StringReader(csv)));

        Assert.Equal(FaultType.None, reading.FaultLabel);
        Assert.Equal(new DateTime(2025, 3, 3), reading.Timestamp);
    }

    [Fact]
    public void Read_BadNumber_ReportsLineNumber()
    {
        var csv = $"""
            {Header}
            2025-03-03T00:00:00,GEN-01,1500,60,84,4.5,92,474,2.5,153,None
            2025-03-03T00:01:00,GEN-01,1500,sixty,84,4.5,92,474,2.5,153,None
            """;

        var ex = Assert.Throws<SensorLogFormatException>(() => SensorCsv.Read(new StringReader(csv)));

        Assert.Equal(3, ex.LineNumber);
        Assert.Contains("LoadPercent", ex.Message);
    }

    [Fact]
    public void Read_MissingColumn_IsReported()
    {
        var csv = """
            Timestamp,EngineId,Rpm
            2025-03-03T00:00:00,GEN-01,1500
            """;

        var ex = Assert.Throws<SensorLogFormatException>(() => SensorCsv.Read(new StringReader(csv)));

        Assert.Contains("CoolantTempC", ex.Message);
    }

    [Fact]
    public void Read_EmptyFile_Throws()
    {
        Assert.Throws<SensorLogFormatException>(() => SensorCsv.Read(new StringReader("")));
    }
}
