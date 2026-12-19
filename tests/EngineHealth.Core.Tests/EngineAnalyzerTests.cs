using EngineHealth.Core.Analysis;
using EngineHealth.Core.Data;
using EngineHealth.Core.Detection;
using EngineHealth.Core.Evaluation;
using EngineHealth.Core.Models;
using EngineHealth.Core.Rules;

namespace EngineHealth.Core.Tests;

public class EngineAnalyzerTests
{
    [Fact]
    public void GroupedOverload_GivesSameResultAsFlat_AndWorksSingleThreaded()
    {
        var data = SyntheticDataGenerator.Generate(new GeneratorOptions { EngineCount = 2, Days = 3, Seed = 4 });
        var rules = RuleSet.Load(Path.Combine(TestData.RulesDirectory, "troubleshooting.json"));

        var flat = new EngineAnalyzer(TestData.Limits, rules).Analyze(data.Readings);
        var grouped = new EngineAnalyzer(TestData.Limits, rules, new AnalysisOptions { MaxDegreeOfParallelism = 1 })
            .Analyze(EngineLog.GroupByEngine(data.Readings));

        Assert.Equal(flat.AllAnomalies, grouped.AllAnomalies);
        Assert.Equal(flat.Engines.Select(e => e.Health), grouped.Engines.Select(e => e.Health));
    }

    [Fact]
    public void DefaultParallelism_LeavesOneCoreFree()
    {
        Assert.Equal(Math.Max(1, Environment.ProcessorCount - 1), new AnalysisOptions().MaxDegreeOfParallelism);
    }

    [Fact]
    public void LowResourceMode_SkipsMlNetButStillDetectsFaults()
    {
        var data = SyntheticDataGenerator.Generate(new GeneratorOptions { EngineCount = 5, Days = 4, Seed = 11 });
        var rules = RuleSet.Load(Path.Combine(TestData.RulesDirectory, "troubleshooting.json"));

        var result = new EngineAnalyzer(TestData.Limits, rules, new AnalysisOptions { UseMlNetSpikeDetector = false }).Analyze(data.Readings);

        Assert.DoesNotContain(result.Evaluation.Detectors, d => d.DetectorName == MlNetSpikeDetector.DetectorName);
        Assert.DoesNotContain(result.AllAnomalies, a => a.DetectorName.Contains(MlNetSpikeDetector.DetectorName));
        var combined = result.Evaluation.Detectors.Single(d => d.DetectorName == DetectorEvaluator.CombinedName);
        Assert.Equal(1.0, combined.OverallDetectionRate);
    }
}
