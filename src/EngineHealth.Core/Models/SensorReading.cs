namespace EngineHealth.Core.Models;

/// <summary>One row of an engine log: all sensor values for one operating minute.</summary>
public sealed record SensorReading
{
    public required DateTime Timestamp { get; init; }
    public required string EngineId { get; init; }
    public double Rpm { get; init; }
    public double LoadPercent { get; init; }
    public double CoolantTempC { get; init; }
    public double OilPressureBar { get; init; }
    public double OilTempC { get; init; }
    public double ExhaustGasTempC { get; init; }
    public double VibrationMmS { get; init; }
    public double FuelRateLph { get; init; }

    /// <summary>Ground truth from the generator. Detection never reads it; evaluation does.</summary>
    public FaultType FaultLabel { get; init; } = FaultType.None;
}

public enum FaultType
{
    None,
    CoolantLeak,
    OilPumpWear,
    BearingWear,
    InjectorFault,
    SensorGlitch,
}
