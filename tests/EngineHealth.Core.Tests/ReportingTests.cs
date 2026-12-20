using EngineHealth.Core.Analysis;
using EngineHealth.Core.Evaluation;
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
        Assert.Contains("<svg", html); // logo is inline, not a linked image
        Assert.Contains("sample &lt;fleet&gt;.csv", html);
        Assert.Contains("Fleet summary", html);
        Assert.Contains("Detector evaluation", html);
        Assert.All(Result.Value.Engines, e => Assert.Contains($"id=\"{e.EngineId.ToLowerInvariant()}\"", html));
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
        ], TestData.Limits);

        Assert.Equal(2, episodes.Count);
        Assert.Equal(3, episodes[0].Count);
        Assert.Equal(Severity.Critical, episodes[0].Severity);
        Assert.Equal(103, episodes[0].PeakValue);
        Assert.Equal(t.AddMinutes(5), episodes[0].End);
    }

    [Fact]
    public void Episodes_PeakOfARampIsItsWorstValue()
    {
        var t = new DateTime(2025, 1, 1);
        var run = new[] { 96.0, 120, 121, 122 }.Select((v, i) =>
            new Anomaly("GEN-01", Sensor.CoolantTempC, t.AddMinutes(i), v, Severity.Warning, "Limits", v));

        var episode = Assert.Single(AnomalyEpisodes.Group(run, TestData.Limits));

        Assert.Equal(122, episode.PeakValue);
    }

    [Fact]
    public void Episodes_PeakForLowLimitIsTheLowestValue()
    {
        var t = new DateTime(2025, 1, 1);
        var run = new[] { 2.9, 2.2, 2.6 }.Select((v, i) =>
            new Anomaly("GEN-01", Sensor.OilPressureBar, t.AddMinutes(i), v, Severity.Warning, "Limits", v));

        Assert.Equal(2.2, Assert.Single(AnomalyEpisodes.Group(run, TestData.Limits)).PeakValue);
    }

    [Fact]
    public void Episodes_StatisticalRunInsideTheBandFallsBackToFurthestFromMedian()
    {
        var t = new DateTime(2025, 1, 1);
        var run = new[] { 80.0, 81, 80, 90 }.Select((v, i) =>
            new Anomaly("GEN-01", Sensor.CoolantTempC, t.AddMinutes(i), v, Severity.Warning, "RollingZScore", 4));

        Assert.Equal(90, Assert.Single(AnomalyEpisodes.Group(run, TestData.Limits)).PeakValue);
    }

    [Fact]
    public void HtmlReport_WithNoEngines_StillRenders()
    {
        var empty = new AnalysisResult([], new EvaluationReport([], Severity.Warning), TestData.Limits, new AnalysisOptions());

        var html = HtmlReportWriter.Build(empty, "empty.csv", new DateTime(2025, 6, 1));

        Assert.Contains("No engines in this log", html);
        Assert.Contains("Detector evaluation", html);
    }

    [Fact]
    public void HtmlReport_UsesConfiguredRSquaredAndSluggedAnchors()
    {
        var engine = Result.Value.Engines[0] with { EngineId = "Gen Set #1", Predictions = [] };
        var custom = Result.Value with { Engines = [engine], Options = new AnalysisOptions { MinRSquared = 0.65 } };

        var html = HtmlReportWriter.Build(custom, "x.csv", new DateTime(2025, 6, 1));

        Assert.Contains("R² &lt; 0.65", html);
        Assert.DoesNotContain("R² &lt; 0.5 ", html);
        Assert.Contains("id=\"gen-set--1\"", html);
        Assert.Contains("href=\"#gen-set--1\"", html);
    }

    [Fact]
    public void AnomalyCsv_NeutralisesFormulaInjection()
    {
        var buffer = new StringWriter();
        var a = new Anomaly("=HYPERLINK(\"x\")", Sensor.CoolantTempC, new DateTime(2025, 1, 1), 99, Severity.Warning, "@evil", 1);

        AnomalyCsvWriter.Write(buffer, [a]);

        var text = buffer.ToString();
        Assert.Contains("'=HYPERLINK", text);
        Assert.Contains("'@evil", text);
    }
}
