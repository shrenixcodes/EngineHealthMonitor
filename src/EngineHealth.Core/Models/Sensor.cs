namespace EngineHealth.Core.Models;

public enum Sensor
{
    Rpm,
    LoadPercent,
    CoolantTempC,
    OilPressureBar,
    OilTempC,
    ExhaustGasTempC,
    VibrationMmS,
    FuelRateLph,
}

public static class Sensors
{
    public static IReadOnlyList<Sensor> All { get; } = Enum.GetValues<Sensor>();

    // Rpm and load describe how the engine is being run, not how healthy it is,
    // so anomaly detection and the health score only look at these channels.
    public static IReadOnlyList<Sensor> Monitored { get; } =
    [
        Sensor.CoolantTempC,
        Sensor.OilPressureBar,
        Sensor.OilTempC,
        Sensor.ExhaustGasTempC,
        Sensor.VibrationMmS,
        Sensor.FuelRateLph,
    ];

    public static double ValueOf(this SensorReading reading, Sensor sensor) => sensor switch
    {
        Sensor.Rpm => reading.Rpm,
        Sensor.LoadPercent => reading.LoadPercent,
        Sensor.CoolantTempC => reading.CoolantTempC,
        Sensor.OilPressureBar => reading.OilPressureBar,
        Sensor.OilTempC => reading.OilTempC,
        Sensor.ExhaustGasTempC => reading.ExhaustGasTempC,
        Sensor.VibrationMmS => reading.VibrationMmS,
        Sensor.FuelRateLph => reading.FuelRateLph,
        _ => throw new ArgumentOutOfRangeException(nameof(sensor), sensor, null),
    };

    public static string DisplayName(this Sensor sensor) => sensor switch
    {
        Sensor.Rpm => "Engine speed",
        Sensor.LoadPercent => "Load",
        Sensor.CoolantTempC => "Coolant temperature",
        Sensor.OilPressureBar => "Oil pressure",
        Sensor.OilTempC => "Oil temperature",
        Sensor.ExhaustGasTempC => "Exhaust gas temperature",
        Sensor.VibrationMmS => "Vibration",
        Sensor.FuelRateLph => "Fuel rate",
        _ => sensor.ToString(),
    };

    public static string Unit(this Sensor sensor) => sensor switch
    {
        Sensor.Rpm => "rpm",
        Sensor.LoadPercent => "%",
        Sensor.CoolantTempC or Sensor.OilTempC or Sensor.ExhaustGasTempC => "°C",
        Sensor.OilPressureBar => "bar",
        Sensor.VibrationMmS => "mm/s",
        Sensor.FuelRateLph => "L/h",
        _ => "",
    };
}
