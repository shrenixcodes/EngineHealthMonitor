using EngineHealth.Core.Models;
using Microsoft.ML;
using Microsoft.ML.Data;

namespace EngineHealth.Core.Detection;

/// <summary>
/// Wraps ML.NET's IID spike detector (adaptive kernel density + martingale scores). It learns what
/// "normal" looks like over the last <c>historyLength</c> points and flags values with a tiny p-value.
/// </summary>
public sealed class MlNetSpikeDetector(double confidence = 99.0, int historyLength = 60, double warningPValue = 1e-4)
    : IAnomalyDetector
{
    public const string DetectorName = "MlNetSpike";

    public string Name => DetectorName;

    public IReadOnlyList<Anomaly> Detect(SensorSeries series)
    {
        if (series.Count < historyLength * 2)
        {
            return [];
        }

        // MLContext isn't thread-safe and sensors run in parallel, so each call gets its own (seeded for repeatability).
        var ml = new MLContext(seed: 1);
        var data = ml.Data.LoadFromEnumerable(series.Values.Select(v => new Point { Value = (float)v }));
        var pipeline = ml.Transforms.DetectIidSpike(
            outputColumnName: nameof(Prediction.Output),
            inputColumnName: nameof(Point.Value),
            confidence: confidence,
            pvalueHistoryLength: historyLength);

        var transformed = pipeline.Fit(data).Transform(data);
        var predictions = ml.Data.CreateEnumerable<Prediction>(transformed, reuseRowObject: true);

        var anomalies = new List<Anomaly>();
        var i = 0;
        foreach (var p in predictions)
        {
            // Output = [alert, raw score, p-value]. Skip the warm-up period where p-values are unreliable.
            if (i >= historyLength && p.Output[0] > 0)
            {
                var pValue = p.Output[2];
                var severity = pValue <= warningPValue ? Severity.Warning : Severity.Info;
                anomalies.Add(new Anomaly(series.EngineId, series.Sensor, series.Times[i], series.Values[i], severity, Name, 1 - pValue));
            }

            i++;
        }

        return anomalies;
    }

    private sealed class Point
    {
        public float Value { get; set; }
    }

    private sealed class Prediction
    {
        [VectorType(3)]
        public double[] Output { get; set; } = [];
    }
}
