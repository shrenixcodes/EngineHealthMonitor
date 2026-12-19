using EngineHealth.Core.Evaluation;
using EngineHealth.Core.Models;

namespace EngineHealth.Core.Tests;

public class EvaluationTests
{
    private static readonly DateTime Start = new(2025, 1, 1);

    // 10 normal minutes, then a 10-minute coolant leak.
    private static readonly IReadOnlyList<SensorReading> Readings = Enumerable.Range(0, 20)
        .Select(i => new SensorReading
        {
            Timestamp = Start.AddMinutes(i),
            EngineId = "GEN-01",
            FaultLabel = i >= 10 ? FaultType.CoolantLeak : FaultType.None,
        })
        .ToList();

    private static Anomaly Alarm(int minute, Sensor sensor, Severity severity = Severity.Warning) =>
        new("GEN-01", sensor, Start.AddMinutes(minute), 0, severity, "Test", 0);

    private static DetectorEvaluation Evaluate(params Anomaly[] anomalies) =>
        DetectorEvaluator.Evaluate(Readings, new Dictionary<string, IReadOnlyList<Anomaly>> { ["Test"] = anomalies }).Detectors.Single();

    [Fact]
    public void FindsContiguousEpisodes()
    {
        var episode = Assert.Single(DetectorEvaluator.FindEpisodes(Readings));

        Assert.Equal(FaultType.CoolantLeak, episode.Fault);
        Assert.Equal(Start.AddMinutes(10), episode.Start);
        Assert.Equal(Start.AddMinutes(19), episode.End);
    }

    [Fact]
    public void Detection_MeasuresTimeFromOnset()
    {
        var result = Evaluate(Alarm(14, Sensor.CoolantTempC), Alarm(16, Sensor.CoolantTempC));

        var leak = result.Faults.Single(f => f.Fault == FaultType.CoolantLeak);
        Assert.Equal(1.0, leak.DetectionRate);
        Assert.Equal(TimeSpan.FromMinutes(4), leak.MeanTimeToDetection);
    }

    [Fact]
    public void AlarmOnUnrelatedSensor_DoesNotCountAsDetection()
    {
        var result = Evaluate(Alarm(14, Sensor.VibrationMmS));

        Assert.Equal(0, result.Faults.Single(f => f.Fault == FaultType.CoolantLeak).Detected);
    }

    [Fact]
    public void FalsePositiveRate_CountsAlarmMinutesOnHealthyReadings()
    {
        // Two alarms in the same minute count once; Info is below the alarm level.
        var result = Evaluate(
            Alarm(2, Sensor.CoolantTempC),
            Alarm(2, Sensor.OilTempC),
            Alarm(5, Sensor.OilTempC, Severity.Info),
            Alarm(15, Sensor.CoolantTempC));

        Assert.Equal(1, result.FalseAlarmMinutes);
        Assert.Equal(10, result.NormalMinutes);
        Assert.Equal(0.1, result.FalsePositiveRate, 6);
    }

    [Fact]
    public void FiveMinuteSampling_FormsOneEpisode()
    {
        var log = Enumerable.Range(0, 20)
            .Select(i => new SensorReading { Timestamp = Start.AddMinutes(i * 5), EngineId = "GEN-01", FaultLabel = i >= 10 ? FaultType.CoolantLeak : FaultType.None })
            .ToList();

        var episode = Assert.Single(DetectorEvaluator.FindEpisodes(log));

        Assert.Equal(Start.AddMinutes(50), episode.Start);
        Assert.Equal(Start.AddMinutes(95), episode.End);
    }

    [Fact]
    public void AlarmsWithoutReadings_AreNotFalseAlarms()
    {
        var result = Evaluate(Alarm(500, Sensor.CoolantTempC), Alarm(-3, Sensor.CoolantTempC));

        Assert.Equal(0, result.FalseAlarmMinutes);
    }

    [Fact]
    public void DuplicateRows_DoNotInflateNormalMinutes()
    {
        var doubled = Readings.Concat(Readings).ToList();

        var result = DetectorEvaluator.Evaluate(doubled, new Dictionary<string, IReadOnlyList<Anomaly>> { ["Test"] = [] }).Detectors.Single();

        Assert.Equal(10, result.NormalMinutes);
    }
}
