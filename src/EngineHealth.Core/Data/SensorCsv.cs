using System.Globalization;
using CsvHelper;
using EngineHealth.Core.Models;

namespace EngineHealth.Core.Data;

/// <summary>
/// Reads and writes engine logs in the project's CSV format. Columns are looked up by
/// header name, so their order doesn't matter, and FaultLabel is optional.
/// </summary>
public static class SensorCsv
{
    public const string TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss";

    private static readonly string[] AcceptedTimestampFormats =
        [TimestampFormat, "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF", "yyyy-MM-dd HH:mm"];

    private static readonly string[] Columns =
    [
        "Timestamp", "EngineId", "Rpm", "LoadPercent", "CoolantTempC", "OilPressureBar",
        "OilTempC", "ExhaustGasTempC", "VibrationMmS", "FuelRateLph", "FaultLabel",
    ];

    // Files must read the same on every machine, whatever the user's regional settings.
    private static readonly CsvReaderOptions ReaderOptions = new()
    {
        Separator = ',',
        TrackLineNumbers = true,
        MissingField = CsvMissingFieldHandling.ReturnEmpty,
        FormatProvider = CultureInfo.InvariantCulture,
    };

    private static readonly CsvWriterOptions WriterOptions = new() { Separator = ',', FormatProvider = CultureInfo.InvariantCulture };

    public static IReadOnlyList<SensorReading> Read(string path)
    {
        using var reader = new StreamReader(path);
        return Read(reader);
    }

    public static IReadOnlyList<SensorReading> Read(TextReader text)
    {
        var readings = new List<SensorReading>();
        ReadInto(text, readings.Add);
        return readings;
    }

    /// <summary>Loads straight into one time-ordered list per engine, so no second copy of the log is ever held.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<SensorReading>> ReadByEngine(string path)
    {
        using var reader = new StreamReader(path);
        return ReadByEngine(reader);
    }

    public static IReadOnlyDictionary<string, IReadOnlyList<SensorReading>> ReadByEngine(TextReader text)
    {
        var lists = new Dictionary<string, List<SensorReading>>(StringComparer.Ordinal);
        List<SensorReading>? last = null;
        string? lastId = null;
        ReadInto(text, r =>
        {
            // Rows of one engine usually come in runs, so skip the dictionary lookup for them.
            if (!ReferenceEquals(r.EngineId, lastId))
            {
                if (!lists.TryGetValue(r.EngineId, out last))
                {
                    lists[r.EngineId] = last = [];
                }

                lastId = r.EngineId;
            }

            last!.Add(r);
        });

        return EngineLog.Finish(lists);
    }

    private static void ReadInto(TextReader text, Action<SensorReading> add)
    {
        using var csv = CsvReader.Create(text, ReaderOptions, leaveOpen: true);
        if (csv.Headers.Count == 0)
        {
            throw new SensorLogFormatException(1, "The file is empty.");
        }

        // Every column except FaultLabel is required.
        var index = new int[Columns.Length];
        var missing = new List<string>();
        for (var i = 0; i < Columns.Length; i++)
        {
            if (!csv.TryGetFieldIndex(Columns[i], out index[i]))
            {
                index[i] = -1;
                if (Columns[i] != "FaultLabel")
                {
                    missing.Add(Columns[i]);
                }
            }
        }

        if (missing.Count > 0)
        {
            throw new SensorLogFormatException(1, $"Missing column(s): {string.Join(", ", missing)}.");
        }

        var expectedFields = csv.Headers.Count;
        // One string instance per engine instead of one per row.
        var engineIds = new Dictionary<string, string>(StringComparer.Ordinal);
        while (csv.Read())
        {
            var line = (int)csv.LineNumber;
            if (csv.FieldCount != expectedFields)
            {
                throw new SensorLogFormatException(line, $"expected {expectedFields} fields but found {csv.FieldCount}.");
            }

            var engineId = csv.GetString(index[1]).Trim();
            if (engineId.Length == 0)
            {
                throw new SensorLogFormatException(line, "EngineId is empty.");
            }

            if (!engineIds.TryGetValue(engineId, out var shared))
            {
                engineIds[engineId] = shared = engineId;
            }

            add(new SensorReading
            {
                Timestamp = ParseTimestamp(csv.GetString(index[0]), line),
                EngineId = shared,
                Rpm = ParseNumber(csv, index[2], Columns[2], line),
                LoadPercent = ParseNumber(csv, index[3], Columns[3], line),
                CoolantTempC = ParseNumber(csv, index[4], Columns[4], line),
                OilPressureBar = ParseNumber(csv, index[5], Columns[5], line),
                OilTempC = ParseNumber(csv, index[6], Columns[6], line),
                ExhaustGasTempC = ParseNumber(csv, index[7], Columns[7], line),
                VibrationMmS = ParseNumber(csv, index[8], Columns[8], line),
                FuelRateLph = ParseNumber(csv, index[9], Columns[9], line),
                FaultLabel = index[10] < 0 ? FaultType.None : ParseLabel(csv.GetString(index[10]), line),
            });
        }
    }

    public static void Write(string path, IEnumerable<SensorReading> readings)
    {
        using var writer = new StreamWriter(path);
        Write(writer, readings);
    }

    public static void Write(TextWriter text, IEnumerable<SensorReading> readings)
    {
        using var csv = CsvWriter.Create(text, WriterOptions, leaveOpen: true);
        csv.WriteHeader(Columns);
        foreach (var r in readings)
        {
            csv.WriteField(r.Timestamp, TimestampFormat);
            csv.WriteField(r.EngineId);
            csv.WriteField(r.Rpm, "0.#");
            csv.WriteField(r.LoadPercent, "0.#");
            csv.WriteField(r.CoolantTempC, "0.##");
            csv.WriteField(r.OilPressureBar, "0.###");
            csv.WriteField(r.OilTempC, "0.##");
            csv.WriteField(r.ExhaustGasTempC, "0.#");
            csv.WriteField(r.VibrationMmS, "0.###");
            csv.WriteField(r.FuelRateLph, "0.#");
            csv.WriteField(r.FaultLabel.ToString());
            csv.EndRecord();
        }

        csv.Flush();
    }

    private static DateTime ParseTimestamp(string text, int line) =>
        DateTime.TryParseExact(text.Trim(), AcceptedTimestampFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var value)
            ? value
            : throw new SensorLogFormatException(line, $"Could not read '{text}' as Timestamp (expected {TimestampFormat}).");

    private static double ParseNumber(CsvReader csv, int column, string name, int line)
    {
        var text = csv.GetString(column);
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value)
            ? value
            : throw new SensorLogFormatException(line, $"Could not read '{text}' as {name}.");
    }

    private static FaultType ParseLabel(string text, int line)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return FaultType.None;
        }

        return Enum.TryParse<FaultType>(text.Trim(), ignoreCase: true, out var label) && Enum.IsDefined(label)
            ? label
            : throw new SensorLogFormatException(line, $"Unknown FaultLabel '{text}'.");
    }
}

/// <summary>Thrown when a log file cannot be parsed; carries the 1-based line number.</summary>
public sealed class SensorLogFormatException(int lineNumber, string reason)
    : Exception($"Line {lineNumber}: {reason}")
{
    public int LineNumber { get; } = lineNumber;
    public string Reason { get; } = reason;
}
