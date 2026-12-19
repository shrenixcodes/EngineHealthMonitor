namespace EngineHealth.Core.Models;

/// <summary>
/// One row of an engine log: all sensor values for one operating minute. A struct holding the
/// values as floats (~56 bytes) so millions of rows fit in memory on a small PC; the public
/// properties stay double so callers don't care.
/// </summary>
public readonly record struct SensorReading
{
    private readonly float _rpm, _load, _coolant, _oilPressure, _oilTemp, _egt, _vibration, _fuel;

    public required DateTime Timestamp { get; init; }
    public required string EngineId { get; init; }
    public double Rpm { get => _rpm; init => _rpm = (float)value; }
    public double LoadPercent { get => _load; init => _load = (float)value; }
    public double CoolantTempC { get => _coolant; init => _coolant = (float)value; }
    public double OilPressureBar { get => _oilPressure; init => _oilPressure = (float)value; }
    public double OilTempC { get => _oilTemp; init => _oilTemp = (float)value; }
    public double ExhaustGasTempC { get => _egt; init => _egt = (float)value; }
    public double VibrationMmS { get => _vibration; init => _vibration = (float)value; }
    public double FuelRateLph { get => _fuel; init => _fuel = (float)value; }

    /// <summary>Ground truth from the generator. Detection never reads it; evaluation does.</summary>
    public FaultType FaultLabel { get; init; }
}

public enum FaultType : byte
{
    None,
    CoolantLeak,
    OilPumpWear,
    BearingWear,
    InjectorFault,
    SensorGlitch,
}
