using System.Globalization;
using System.Text;
using CsvHelper;
using EngineHealth.Core.Data;
using EngineHealth.Core.Models;

namespace EngineHealth.Core.Reporting;

/// <summary>Writes every anomaly (all severities) as a flat CSV for spreadsheets or further analysis.</summary>
public static class AnomalyCsvWriter
{
    public static void Write(string path, IEnumerable<Anomaly> anomalies)
    {
        // BOM so Excel reads the unit column (°C) as UTF-8.
        using var writer = new StreamWriter(path, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        Write(writer, anomalies);
    }

    public static void Write(TextWriter text, IEnumerable<Anomaly> anomalies)
    {
        using var csv = CsvWriter.Create(text, new CsvWriterOptions { Separator = ',', FormatProvider = CultureInfo.InvariantCulture }, leaveOpen: true);
        csv.WriteHeader(["Timestamp", "EngineId", "Sensor", "Value", "Unit", "Severity", "Detector", "Score"]);
        foreach (var a in anomalies)
        {
            csv.WriteField(a.Timestamp, SensorCsv.TimestampFormat);
            csv.WriteField(Safe(a.EngineId));
            csv.WriteField(a.Sensor.ToString());
            csv.WriteField(a.Value, "0.###");
            csv.WriteField(a.Sensor.Unit());
            csv.WriteField(a.Severity.ToString());
            csv.WriteField(Safe(a.DetectorName));
            csv.WriteField(a.Score, "0.####");
            csv.EndRecord();
        }

        csv.Flush();
    }

    // Spreadsheets run a leading = + - @ as a formula; a leading quote makes the cell plain text.
    private static string Safe(string text) =>
        text.Length > 0 && text[0] is '=' or '+' or '-' or '@' ? "'" + text : text;
}
