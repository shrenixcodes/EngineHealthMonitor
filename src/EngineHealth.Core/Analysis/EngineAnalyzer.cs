using EngineHealth.Core.Configuration;
using EngineHealth.Core.Detection;
using EngineHealth.Core.Evaluation;
using EngineHealth.Core.Health;
using EngineHealth.Core.Models;
using EngineHealth.Core.Prediction;
using EngineHealth.Core.Rules;

namespace EngineHealth.Core.Analysis;

public sealed record AnalysisOptions
{
    public int ZScoreWindow { get; init; } = 60;
    public double ZScoreThreshold { get; init; } = 3.0;
    public TimeSpan RecentWindow { get; init; } = TimeSpan.FromHours(24);
    public double MinRSquared { get; init; } = 0.5;

    /// <summary>Worker threads for detection. Leaves one core free so the UI stays responsive.</summary>
    public int MaxDegreeOfParallelism { get; init; } = Math.Max(1, Environment.ProcessorCount - 1);

    /// <summary>
    /// Runs the ML.NET spike detector. It costs about three quarters of the analysis CPU, and on the
    /// synthetic fleet the z-score and limit detectors already catch every fault it does, so
    /// low-resource mode turns it off.
    /// </summary>
    public bool UseMlNetSpikeDetector { get; init; } = true;

    /// <summary>True on machines with two cores or fewer, or less than 4 GB of memory available to .NET.</summary>
    public static bool IsLowEndMachine =>
        Environment.ProcessorCount <= 2 || GC.GetGCMemoryInfo().TotalAvailableMemoryBytes < 4L * 1024 * 1024 * 1024;
}

public sealed record EngineAnalysis(
    string EngineId,
    IReadOnlyList<SensorReading> Readings,
    IReadOnlyList<Anomaly> Anomalies,
    HealthScore Health,
    IReadOnlyList<Diagnosis> Diagnoses,
    IReadOnlyList<MaintenancePrediction> Predictions);

public sealed record AnalysisResult(
    IReadOnlyList<EngineAnalysis> Engines,
    EvaluationReport Evaluation,
    SensorLimits Limits,
    AnalysisOptions Options)
{
    public IEnumerable<Anomaly> AllAnomalies => Engines.SelectMany(e => e.Anomalies);
}

public sealed record AnalysisProgress(string Stage, double Fraction);

/// <summary>The full pipeline: detect → merge → evaluate → score health → match rules → predict.</summary>
public sealed class EngineAnalyzer(SensorLimits limits, RuleSet rules, AnalysisOptions? options = null)
{
    public AnalysisOptions Options { get; } = options ?? new AnalysisOptions();

    public AnalysisResult Analyze(
        IReadOnlyList<SensorReading> readings,
        IProgress<AnalysisProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        Analyze(EngineLog.GroupByEngine(readings), progress, cancellationToken);

    /// <summary>Analyses readings that are already grouped per engine and time-ordered (see <see cref="Data.SensorCsv.ReadByEngine(string)"/>).</summary>
    public AnalysisResult Analyze(
        IReadOnlyDictionary<string, IReadOnlyList<SensorReading>> engines,
        IProgress<AnalysisProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        // Detection is most of the work, so it gets most of the progress bar.
        List<IAnomalyDetector> detectors = [new RollingZScoreDetector(Options.ZScoreWindow, Options.ZScoreThreshold)];
        if (Options.UseMlNetSpikeDetector)
        {
            detectors.Add(new MlNetSpikeDetector());
        }

        detectors.Add(new StaticLimitDetector(limits));
        var pipeline = new DetectionPipeline(detectors);
        var detection = pipeline.Run(
            engines,
            new RelayProgress<double>(f => progress?.Report(new AnalysisProgress("Detecting anomalies", f * 0.8))),
            cancellationToken,
            Options.MaxDegreeOfParallelism);

        progress?.Report(new AnalysisProgress("Evaluating detectors", 0.8));
        var evaluation = DetectorEvaluator.Evaluate(
            engines,
            new Dictionary<string, IReadOnlyList<Anomaly>>(detection.ByDetector) { [DetectorEvaluator.CombinedName] = detection.Merged });

        var health = new HealthScoreCalculator(limits, Options.RecentWindow);
        var ruleEngine = new RuleEngine(rules, Options.MinRSquared);
        var predictor = new MaintenancePredictor(limits, new PredictionOptions { Window = Options.RecentWindow, MinRSquared = Options.MinRSquared });
        var observationOptions = new ObservationOptions { TrendWindow = Options.RecentWindow };
        var anomaliesByEngine = detection.Merged.GroupBy(a => a.EngineId).ToDictionary(g => g.Key, g => (IReadOnlyList<Anomaly>)g.ToList());

        // Engines are independent, so score them in parallel; results keep the engine order.
        var engineList = engines.ToList();
        var results = new EngineAnalysis[engineList.Count];
        var done = 0;
        Parallel.For(0, engineList.Count, new ParallelOptions { CancellationToken = cancellationToken, MaxDegreeOfParallelism = Options.MaxDegreeOfParallelism }, i =>
        {
            var (engineId, engineReadings) = engineList[i];
            var anomalies = anomaliesByEngine.GetValueOrDefault(engineId) ?? [];
            var observations = SensorObservations.Build(engineReadings, anomalies, limits, observationOptions);
            var predictions = predictor.Predict(engineId, engineReadings);

            results[i] = new EngineAnalysis(
                engineId,
                engineReadings,
                anomalies,
                health.Calculate(engineReadings, anomalies, predictions),
                ruleEngine.Evaluate(observations),
                predictions);

            progress?.Report(new AnalysisProgress("Scoring engines", 0.8 + 0.2 * Interlocked.Increment(ref done) / engineList.Count));
        });

        return new AnalysisResult(results, evaluation, limits, Options);
    }

    // Unlike Progress<T>, reports immediately on the calling thread; the caller's own IProgress handles marshalling.
    private sealed class RelayProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
