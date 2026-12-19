using EngineHealth.Core.Analysis;
using EngineHealth.Core.Data;
using EngineHealth.Core.Models;
using EngineHealth.Core.Reporting;
using EngineHealth.Core.Rules;

namespace EngineHealth.Core.Tests;

public class ReportingTests
{
    private static readonly Lazy<AnalysisResult> Result = new(() =>
    {
        var data = SyntheticDataGenerator.Generate(new GeneratorOptions { EngineCount = 3, Days = 3, Seed = 9 });
        var rules = RuleSet.Load(Path.Combine(TestData.RulesDirectory, "troubleshooting.json"));
        return new EngineAnalyzer(TestData.Limits, rules).Analyze(data.Readings);
    });

    [Fact]
    public void HtmlReport_IsSelfContainedAndCoversEverySection()
    {
        var html = HtmlReportWriter.Build(Result.Value, "sample <fleet>.csv", new DateTime(2025, 6, 1, 12, 0, 0));

        Assert.StartsWith("<!DOCTYPE html>", html);
        Assert.Contains("<style>", html);
        Assert.DoesNotContain("<script", html);
        Assert.DoesNotContain("<link", html);
        Assert.DoesNotContain("src=\"http", html);
        Assert.Contains("sample &lt;fleet&gt;.csv", html);
        Assert.Contains("Fleet summary", html);
        Assert.Contains("Detector evaluation", html);
        Assert.All(Result.Value.Engines, e => Assert.Contains($"id=\"{e.EngineId}\"", html));
    }

    [Fact]
    public void AnomalyCsv_HasOneRowPerAnomaly()
    {
        var anomalies = Result.Value.AllAnomalies.ToList();
        var buffer = new StringWriter();

        AnomalyCsvWriter.Write(buffer, anomalies);

        var lines = buffer.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("Timestamp,EngineId,Sensor,Value,Unit,Severity,Detector,Score", lines[0].TrimEnd('\r'));
        Assert.Equal(anomalies.Count + 1, lines.Length);
    }

    [Fact]
    public void Episodes_GroupAlarmsThatAreCloseTogether()
    {
        var t = new DateTime(2025, 1, 1);
        Anomaly Alarm(int minute, double value, Severity severity = Severity.Warning) =>
            new("GEN-01", Sensor.CoolantTempC, t.AddMinutes(minute), value, severity, "Limits", value);

        var episodes = AnomalyEpisodes.Group(
        [
            Alarm(0, 96), Alarm(1, 97), Alarm(5, 103, Severity.Critical), // one episode
            Alarm(60, 96),                                                // a second, after a long gap
            Alarm(61, 85, Severity.Info),                                 // info is not an alarm
        ]);

        Assert.Equal(2, episodes.Count);
        Assert.Equal(3, episodes[0].Count);
        Assert.Equal(Severity.Critical, episodes[0].Severity);
        Assert.Equal(103, episodes[0].PeakValue);
        Assert.Equal(t.AddMinutes(5), episodes[0].End);
    }
}
