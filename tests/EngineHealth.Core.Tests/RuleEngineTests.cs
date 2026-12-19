using System.Globalization;
using EngineHealth.Core.Analysis;
using EngineHealth.Core.Configuration;
using EngineHealth.Core.Data;
using EngineHealth.Core.Models;
using EngineHealth.Core.Rules;

namespace EngineHealth.Core.Tests;

public class RuleEngineTests
{
    private static readonly DateTime Start = new(2025, 1, 1);

    private static SensorObservation Observation(
        Sensor sensor,
        double slope = 0,
        double rSquared = 0,
        bool high = false,
        bool low = false,
        int recentSpikes = 0,
        IReadOnlyList<Anomaly>? isolated = null) =>
        new(sensor, 0, null, high, low,
            new Trend(sensor, slope, 0, rSquared, Start, Start.AddHours(24), 0, 0, 60, 40, 80, 48),
            recentSpikes, isolated ?? []);

    private static Dictionary<Sensor, SensorObservation> AllNormal() =>
        Sensors.All.ToDictionary(s => s, s => Observation(s));

    private const string OilRule = """
        { "rules": [ {
            "id": "OIL-01", "title": "Oil pump",
            "conditions": [
              { "sensor": "OilPressureBar", "direction": "falling" },
              { "sensor": "OilTempC", "direction": "rising" } ],
            "likelyCause": "Oil pump wear", "checks": [ "Check oil level", "Check filter" ], "severity": "Critical" } ] }
        """;

    [Fact]
    public void Rule_MatchesOnlyWhenAllConditionsHold()
    {
        var engine = new RuleEngine(RuleSet.Parse(OilRule));
        var observations = AllNormal();
        observations[Sensor.OilPressureBar] = Observation(Sensor.OilPressureBar, slope: -0.05, rSquared: 0.95);

        Assert.Empty(engine.Evaluate(observations));

        observations[Sensor.OilTempC] = Observation(Sensor.OilTempC, slope: 0.15, rSquared: 0.9);
        var diagnosis = Assert.Single(engine.Evaluate(observations));

        Assert.Equal("OIL-01", diagnosis.Rule.Id);
        Assert.Equal(["Check oil level", "Check filter"], diagnosis.Rule.Checks);
        Assert.Equal(2, diagnosis.Evidence.Count);
    }

    [Fact]
    public void Rule_IgnoresTrendWithPoorFit()
    {
        var observations = AllNormal();
        observations[Sensor.OilPressureBar] = Observation(Sensor.OilPressureBar, slope: -0.05, rSquared: 0.3);
        observations[Sensor.OilTempC] = Observation(Sensor.OilTempC, slope: 0.15, rSquared: 0.9);

        Assert.Empty(new RuleEngine(RuleSet.Parse(OilRule)).Evaluate(observations));
    }

    [Fact]
    public void AnySensorCondition_MatchesWhicheverSensorHasTheSpike()
    {
        var rules = RuleSet.Parse("""
            { "rules": [ { "id": "SENS-01", "title": "Glitch", "likelyCause": "Sensor fault",
              "conditions": [ { "sensor": "any", "direction": "isolatedSpike" } ], "severity": "Info" } ] }
            """);
        var observations = AllNormal();
        var spike = new Anomaly("GEN-01", Sensor.ExhaustGasTempC, Start, 900, Severity.Warning, "MlNetSpike+ZScore", 20);
        observations[Sensor.ExhaustGasTempC] = Observation(Sensor.ExhaustGasTempC, isolated: [spike]);

        var diagnosis = Assert.Single(new RuleEngine(rules).Evaluate(observations));

        Assert.Contains("Exhaust gas temperature", Assert.Single(diagnosis.Evidence));
    }

    [Fact]
    public void Diagnoses_AreOrderedBySeverity()
    {
        var rules = RuleSet.Parse("""
            { "rules": [
              { "id": "A", "likelyCause": "minor", "conditions": [ { "sensor": "CoolantTempC", "direction": "normal" } ], "severity": "Info" },
              { "id": "B", "likelyCause": "major", "conditions": [ { "sensor": "CoolantTempC", "direction": "normal" } ], "severity": "Critical" } ] }
            """);

        var diagnoses = new RuleEngine(rules).Evaluate(AllNormal());

        Assert.Equal(["B", "A"], diagnoses.Select(d => d.Rule.Id));
    }

    [Theory]
    [InlineData("""{ "rules": [ { "id": "X", "likelyCause": "c", "conditions": [ { "sensor": "Turbo", "direction": "high" } ] } ] }""")]
    [InlineData("""{ "rules": [ { "id": "X", "likelyCause": "c", "conditions": [] } ] }""")]
    [InlineData("""{ "rules": [ { "id": "X", "likelyCause": "c", "conditions": [ { "sensor": "Rpm", "direction": "sideways" } ] } ] }""")]
    public void InvalidRuleFile_IsRejectedWithAClearError(string json)
    {
        Assert.Throws<InvalidDataException>(() => RuleSet.Parse(json));
    }

    [Fact]
    public void ShippedRuleFile_LoadsAtLeastTenRules()
    {
        var rules = RuleSet.Load(Path.Combine(TestData.RulesDirectory, "troubleshooting.json"));

        Assert.True(rules.Rules.Count >= 10);
        Assert.All(rules.Rules, r => Assert.NotEmpty(r.Checks));
        Assert.Equal(rules.Rules.Count, rules.Rules.Select(r => r.Id).Distinct().Count());
    }

    [Theory]
    [InlineData(FaultType.CoolantLeak, "COOL-01")]
    [InlineData(FaultType.OilPumpWear, "OIL-01")]
    [InlineData(FaultType.BearingWear, "VIB-01")]
    [InlineData(FaultType.InjectorFault, "INJ-01")]
    public void GeneratedFault_IsDiagnosedByTheMatchingRule(FaultType fault, string expectedRule)
    {
        var options = new GeneratorOptions { EngineCount = 1, Days = 4, Seed = 3 };
        var onset = options.Start.AddDays(4).AddHours(-48);
        var data = SyntheticDataGenerator.Generate(options with { Faults = [new FaultInjection("GEN-01", fault, onset)] });
        var analyzer = new EngineAnalyzer(TestData.Limits, RuleSet.Load(Path.Combine(TestData.RulesDirectory, "troubleshooting.json")));

        var engine = Assert.Single(analyzer.Analyze(data.Readings).Engines);

        Assert.Contains(engine.Diagnoses, d => d.Rule.Id == expectedRule);
    }

    [Fact]
    public void HealthyEngine_GetsNoEngineFaultDiagnosis()
    {
        var data = SyntheticDataGenerator.Generate(new GeneratorOptions { EngineCount = 1, Days = 4, Seed = 3, Faults = [] });
        var analyzer = new EngineAnalyzer(TestData.Limits, RuleSet.Load(Path.Combine(TestData.RulesDirectory, "troubleshooting.json")));

        var engine = Assert.Single(analyzer.Analyze(data.Readings).Engines);

        Assert.Empty(engine.Diagnoses);
        Assert.Empty(engine.Predictions);
        Assert.True(engine.Health.Value >= 90, $"health was {engine.Health.Value}");
    }

    [Fact]
    public void IsolatedSpikeEvidence_ShowsTheMostRecentSpike()
    {
        var spikes = new[] { 1, 5, 9 }.Select(d =>
            new Anomaly("GEN-01", Sensor.CoolantTempC, Start.AddDays(d), 100 + d, Severity.Warning, "RollingZScore", 5)).ToList();
        var observations = AllNormal();
        observations[Sensor.CoolantTempC] = Observation(Sensor.CoolantTempC, isolated: spikes);
        var rules = RuleSet.Parse("""
            { "rules": [ { "id": "S", "title": "Glitch", "conditions": [ { "sensor": "CoolantTempC", "direction": "isolatedSpike" } ],
              "likelyCause": "x", "checks": [ "y" ], "severity": "Warning" } ] }
            """);

        var evidence = Assert.Single(Assert.Single(new RuleEngine(rules).Evaluate(observations)).Evidence);

        Assert.Contains("2025-01-10", evidence);
        Assert.EndsWith("and 2 more", evidence);
    }

    [Fact]
    public void Evidence_FormatsNumbersInvariantlyUnderGermanCulture()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            var observations = AllNormal();
            observations[Sensor.CoolantTempC] = new SensorObservation(Sensor.CoolantTempC, 97.5, Severity.Warning, true, false, null, 0, []);
            var rules = RuleSet.Parse("""
                { "rules": [ { "id": "H", "title": "Hot", "conditions": [ { "sensor": "CoolantTempC", "direction": "high" } ],
                  "likelyCause": "x", "checks": [ "y" ], "severity": "Warning" } ] }
                """);

            var evidence = Assert.Single(Assert.Single(new RuleEngine(rules).Evaluate(observations)).Evidence);

            Assert.Contains("97.5", evidence);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void Observation_CriticalOnlyLimitStillCountsAsAboveNormal()
    {
        var limits = new SensorLimits(new Dictionary<Sensor, SensorLimit> { [Sensor.CoolantTempC] = new(null, null, null, 100) });
        var readings = Enumerable.Range(0, 60).Select(m => new SensorReading
        {
            Timestamp = Start.AddMinutes(m), EngineId = "GEN-01", LoadPercent = 60, CoolantTempC = 105,
        }).ToList();

        var o = SensorObservations.Build(readings, [], limits)[Sensor.CoolantTempC];

        Assert.True(o.AboveNormal);
        Assert.True(o.Satisfies(Direction.High));
        Assert.False(o.Satisfies(Direction.Normal));
    }

    [Fact]
    public void Satisfies_NaNCurrentValueIsNeitherHighLowNorNormal()
    {
        var o = new SensorObservation(Sensor.CoolantTempC, double.NaN, null, false, false, null, 0, []);

        Assert.False(o.Satisfies(Direction.High));
        Assert.False(o.Satisfies(Direction.Low));
        Assert.False(o.Satisfies(Direction.Normal));
    }

    [Fact]
    public void Spike_InTheFirstSamplesIsNotJudgedIsolated()
    {
        var readings = Enumerable.Range(0, 60).Select(m => new SensorReading
        {
            Timestamp = Start.AddMinutes(m), EngineId = "GEN-01", LoadPercent = 60, CoolantTempC = m == 1 ? 140 : 80,
        }).ToList();
        var spike = new Anomaly("GEN-01", Sensor.CoolantTempC, readings[1].Timestamp, 140, Severity.Warning, "RollingZScore", 9);

        var o = SensorObservations.Build(readings, [spike], TestData.Limits)[Sensor.CoolantTempC];

        Assert.Empty(o.IsolatedSpikes);
    }
}
