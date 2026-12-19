using System.Globalization;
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
    public void RoundTrip_IsUnaffectedByCommaDecimalCulture()
    {
        var original = SyntheticDataGenerator.Generate(new GeneratorOptions { EngineCount = 1, Days = 1, Seed = 7 }).Readings.Take(10).ToList();
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            var buffer = new StringWriter(CultureInfo.InvariantCulture);
            SensorCsv.Write(buffer, original);

            Assert.DoesNotContain(";", buffer.ToString());
            var parsed = SensorCsv.Read(new StringReader(buffer.ToString()));
            Assert.Equal(original[3].CoolantTempC, parsed[3].CoolantTempC, 0.01);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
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

    [Fact]
    public void ShortRow_ReportsFieldCount()
    {
        var csv = Header + "\n2025-01-01T00:00:00,GEN-01,1500,50\n";

        var ex = Assert.Throws<SensorLogFormatException>(() => SensorCsv.Read(new StringReader(csv)));

        Assert.Equal(2, ex.LineNumber);
        Assert.Contains("expected 11 fields but found 4", ex.Message);
    }

    [Fact]
    public void ConsecutiveRowsOfOneEngine_ShareTheIdString()
    {
        var csv = Header + "\n2025-01-01T00:00:00,GEN-01,1500,50,80,4.5,90,400,2,100,None\n2025-01-01T00:01:00,GEN-01,1500,50,80,4.5,90,400,2,100,None\n";

        var rows = SensorCsv.Read(new StringReader(csv));

        Assert.Same(rows[0].EngineId, rows[1].EngineId);
    }

    [Fact]
    public void ReadByEngine_GroupsEnginesInIdOrderAndSortsOutOfOrderRows()
    {
        var csv = $"""
            {Header}
            2025-03-03T00:02:00,GEN-02,1500,60,84,4.5,92,474,2.5,153,None
            2025-03-03T00:01:00,GEN-01,1500,60,84,4.5,92,474,2.5,153,None
            2025-03-03T00:00:00,GEN-01,1500,60,84,4.5,92,474,2.5,153,None
            2025-03-03T00:00:00,GEN-02,1500,60,84,4.5,92,474,2.5,153,None
            """;

        var engines = SensorCsv.ReadByEngine(new StringReader(csv));

        Assert.Equal(["GEN-01", "GEN-02"], engines.Keys);
        Assert.Equal([new DateTime(2025, 3, 3, 0, 0, 0), new DateTime(2025, 3, 3, 0, 1, 0)], engines["GEN-01"].Select(r => r.Timestamp));
        Assert.Equal(new DateTime(2025, 3, 3, 0, 0, 0), engines["GEN-02"][0].Timestamp);
    }

    [Fact]
    public void ReadByEngine_KeepsFileOrderForDuplicateTimestamps()
    {
        var csv = $"""
            {Header}
            2025-03-03T00:05:00,GEN-01,1500,60,80,4.5,92,474,2.5,153,None
            2025-03-03T00:00:00,GEN-01,1500,60,81,4.5,92,474,2.5,153,None
            2025-03-03T00:00:00,GEN-01,1500,60,82,4.5,92,474,2.5,153,None
            """;

        var rows = SensorCsv.ReadByEngine(new StringReader(csv))["GEN-01"];

        Assert.Equal([81.0, 82.0, 80.0], rows.Select(r => r.CoolantTempC));
    }

    [Fact]
    public void ReadByEngine_BadNumber_ReportsLineNumber()
    {
        var csv = $"""
            {Header}
            2025-03-03T00:00:00,GEN-01,1500,60,84,4.5,92,474,2.5,153,None
            2025-03-03T00:01:00,GEN-02,1500,sixty,84,4.5,92,474,2.5,153,None
            """;

        var ex = Assert.Throws<SensorLogFormatException>(() => SensorCsv.ReadByEngine(new StringReader(csv)));

        Assert.Equal(3, ex.LineNumber);
    }

    [Fact]
    public void ReadByEngine_MatchesFlatReadGroupedByEngine()
    {
        var buffer = new StringWriter();
        SensorCsv.Write(buffer, SyntheticDataGenerator.Generate(new GeneratorOptions { EngineCount = 3, Days = 1, Seed = 5 }).Readings);

        var direct = SensorCsv.ReadByEngine(new StringReader(buffer.ToString()));
        var viaFlat = EngineLog.GroupByEngine(SensorCsv.Read(new StringReader(buffer.ToString())));

        Assert.Equal(viaFlat.Keys, direct.Keys);
        foreach (var id in direct.Keys)
        {
            Assert.Equal(viaFlat[id], direct[id]);
        }
    }

    [Fact]
    public void ReadByEngine_EmptyFile_Throws()
    {
        Assert.Throws<SensorLogFormatException>(() => SensorCsv.ReadByEngine(new StringReader("")));
    }
}
