using System.Text.Json;
using System.Text.Json.Serialization;
using EngineHealth.Core.Models;

namespace EngineHealth.Core.Configuration;

/// <summary>Static warning/critical thresholds for one sensor. Any bound may be absent.</summary>
public sealed record SensorLimit(double? WarningLow, double? CriticalLow, double? WarningHigh, double? CriticalHigh)
{
    public static SensorLimit None { get; } = new(null, null, null, null);

    /// <summary>Severity of a value against these limits, or null when it is inside the normal band.</summary>
    public Severity? Classify(double value)
    {
        if (value >= CriticalHigh || value <= CriticalLow)
        {
            return Severity.Critical;
        }

        if (value >= WarningHigh || value <= WarningLow)
        {
            return Severity.Warning;
        }

        return null;
    }
}

/// <summary>Per-sensor limits loaded from <c>rules/sensor-limits.json</c>.</summary>
public sealed class SensorLimits(IReadOnlyDictionary<Sensor, SensorLimit> limits)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public SensorLimit For(Sensor sensor) => limits.GetValueOrDefault(sensor, SensorLimit.None);

    public static SensorLimits Load(string path) => Parse(File.ReadAllText(path));

    public static SensorLimits Parse(string json)
    {
        Dictionary<Sensor, SensorLimit> parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<Dictionary<Sensor, SensorLimit>>(json, JsonOptions)
                ?? throw new InvalidDataException("Sensor limits file is empty.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException(
                $"Sensor limits file is not valid: {ex.Message} Keys must be sensor names such as {nameof(Sensor.CoolantTempC)}.", ex);
        }

        foreach (var (sensor, limit) in parsed)
        {
            if (limit is null)
            {
                throw new InvalidDataException($"Limits for {sensor} must be an object.");
            }

            if (limit.WarningHigh > limit.CriticalHigh)
            {
                throw new InvalidDataException($"Limits for {sensor}: warningHigh ({limit.WarningHigh}) must not exceed criticalHigh ({limit.CriticalHigh}).");
            }

            if (limit.WarningLow < limit.CriticalLow)
            {
                throw new InvalidDataException($"Limits for {sensor}: warningLow ({limit.WarningLow}) must not be below criticalLow ({limit.CriticalLow}).");
            }
        }

        return new SensorLimits(parsed);
    }
}
