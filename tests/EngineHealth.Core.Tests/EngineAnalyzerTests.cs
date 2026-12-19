using EngineHealth.Core.Analysis;
using EngineHealth.Core.Data;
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
}
