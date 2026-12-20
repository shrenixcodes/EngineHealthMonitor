using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using EngineHealth.Core.Analysis;
using EngineHealth.Core.Evaluation;
using EngineHealth.Core.Health;
using EngineHealth.Core.Models;

namespace EngineHealth.Core.Reporting;

/// <summary>
/// Renders an analysis as one self-contained HTML file (inline CSS, no scripts or external
/// resources) that can be emailed, archived or printed to PDF.
/// </summary>
public static class HtmlReportWriter
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static void Write(string path, AnalysisResult result, string sourceName, DateTime generatedAt) =>
        File.WriteAllText(path, Build(result, sourceName, generatedAt), Encoding.UTF8);

    public static string Build(AnalysisResult result, string sourceName, DateTime generatedAt)
    {
        var html = new StringBuilder();
        var readings = result.Engines.Sum(e => e.Readings.Count);
        var span = result.Engines.Count == 0
            ? ""
            : $"{D(result.Engines.Min(e => e.Readings[0].Timestamp))} → {D(result.Engines.Max(e => e.Readings[^1].Timestamp))} · ";

        html.Append($"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>Engine health report – {E(sourceName)}</title>
            <style>{Css}</style>
            </head>
            <body>
            <header>
              <h1>{LogoSvg}Engine health report</h1>
              <p class="meta">Source <strong>{E(sourceName)}</strong> · {result.Engines.Count} engines · {readings.ToString("N0", Invariant)} readings ·
              {span}generated {D(generatedAt)}</p>
            </header>
            """);

        if (result.Engines.Count == 0)
        {
            html.Append("<section>\n<p class=\"muted\">No engines in this log.</p>\n</section>\n");
        }
        else
        {
            AppendFleetSummary(html, result);
        }

        foreach (var engine in result.Engines)
        {
            AppendEngine(html, engine, result);
        }

        AppendEvaluation(html, result.Evaluation);
        AppendMethod(html, result);
        html.Append("</body>\n</html>\n");
        return html.ToString();
    }

    private static void AppendFleetSummary(StringBuilder html, AnalysisResult result)
    {
        html.Append("""
            <section>
            <h2>Fleet summary</h2>
            <table>
            <thead><tr><th>Engine</th><th>Health</th><th>Alarms (warning+)</th><th>Findings</th><th>Soonest predicted limit crossing</th></tr></thead>
            <tbody>
            """);

        foreach (var engine in result.Engines.OrderBy(e => e.Health.Value))
        {
            var alarms = engine.Anomalies.Count(a => a.Severity >= Severity.Warning);
            var soonest = engine.Predictions.FirstOrDefault()?.Summary ?? "—";
            html.Append($"""
                <tr><td><a href="#{Slug(engine.EngineId)}">{E(engine.EngineId)}</a></td><td>{Badge(engine.Health)}</td>
                <td class="num">{alarms.ToString("N0", Invariant)}</td><td class="num">{engine.Diagnoses.Count}</td><td>{E(soonest)}</td></tr>
                """);
        }

        html.Append("</tbody></table>\n</section>\n");
    }

    private static void AppendEngine(StringBuilder html, EngineAnalysis engine, AnalysisResult result)
    {
        var h = engine.Health;
        html.Append($"""
            <section id="{Slug(engine.EngineId)}">
            <h2>{E(engine.EngineId)} {Badge(h)}</h2>
            <p class="meta">Penalties: anomalies {F(h.AnomalyPenalty)}, limits {F(h.LimitPenalty)}, trend {F(h.TrendPenalty)}{(h.WorstSensor is { } worst ? $" · main concern: {E(worst.DisplayName())}" : "")}</p>
            """);

        html.Append("<h3>Diagnoses</h3>\n");
        if (engine.Diagnoses.Count == 0)
        {
            html.Append("<p class=\"muted\">No troubleshooting rule matched.</p>\n");
        }

        foreach (var d in engine.Diagnoses)
        {
            html.Append($"""
                <div class="card {d.Rule.Severity.ToString().ToLowerInvariant()}">
                <h4>{E(d.Rule.Title)} <span class="tag">{d.Rule.Severity} · {E(d.Rule.Id)}</span></h4>
                <p><strong>Likely cause:</strong> {E(d.Rule.LikelyCause)}</p>
                <p><strong>Evidence:</strong></p><ul>{string.Concat(d.Evidence.Select(x => $"<li>{E(x)}</li>"))}</ul>
                <p><strong>Recommended checks:</strong></p><ol>{string.Concat(d.Rule.Checks.Select(x => $"<li>{E(x)}</li>"))}</ol>
                </div>
                """);
        }

        html.Append("<h3>Predictions</h3>\n");
        if (engine.Predictions.Count == 0)
        {
            html.Append("<p class=\"muted\">No sensor is trending towards a critical limit (fits with R² &lt; {F(result.Options.MinRSquared)} are not shown).</p>\n");
        }
        else
        {
            html.Append("<table><thead><tr><th>Sensor</th><th>Estimate</th><th>Now (worst load)</th><th>Critical limit</th><th>Trend</th><th>R²</th><th>Confidence</th></tr></thead><tbody>\n");
            foreach (var p in engine.Predictions)
            {
                var unit = p.Sensor.Unit();
                html.Append($"""
                    <tr><td>{E(p.Sensor.DisplayName())}</td><td>{E(p.Summary)}</td><td class="num">{F(p.CurrentValue)} {E(unit)}</td>
                    <td class="num">{F(p.CriticalLimit)} {E(unit)}</td><td class="num">{p.Trend.SlopePerHour.ToString("+0.###;-0.###", Invariant)} {E(unit)}/h</td>
                    <td class="num">{p.Trend.RSquared.ToString("0.00", Invariant)}</td><td>{p.Confidence}</td></tr>
                    """);
            }

            html.Append("</tbody></table>\n");
        }

        var episodes = AnomalyEpisodes.Group(engine.Anomalies, result.Limits);
        html.Append($"<h3>Anomaly episodes <span class=\"muted\">({episodes.Count}; warning and critical alarms, grouped when within {AnomalyEpisodes.DefaultGap.TotalMinutes.ToString("0.##", Invariant)} min of each other)</span></h3>\n");
        if (episodes.Count > 0)
        {
            html.Append("<table><thead><tr><th>Start</th><th>End</th><th>Sensor</th><th>Severity</th><th>Alarms</th><th>Peak</th><th>Detectors</th></tr></thead><tbody>\n");
            foreach (var ep in episodes)
            {
                html.Append($"""
                    <tr><td>{D(ep.Start)}</td><td>{D(ep.End)}</td><td>{E(ep.Sensor.DisplayName())}</td>
                    <td class="{ep.Severity.ToString().ToLowerInvariant()}">{ep.Severity}</td><td class="num">{ep.Count}</td>
                    <td class="num">{F(ep.PeakValue)} {E(ep.Sensor.Unit())}</td><td>{E(ep.Detectors)}</td></tr>
                    """);
            }

            html.Append("</tbody></table>\n");
        }

        html.Append("</section>\n");
    }

    private static void AppendEvaluation(StringBuilder html, EvaluationReport report)
    {
        html.Append("<section>\n<h2>Detector evaluation</h2>\n");
        if (!report.HasLabels)
        {
            html.Append("<p class=\"muted\">The log has no FaultLabel ground truth, so detector accuracy was not scored.</p>\n</section>\n");
            return;
        }

        var faults = report.Detectors[0].Faults.Select(f => f.Fault).ToList();
        html.Append("<table><thead><tr><th>Detector</th>");
        html.Append(string.Concat(faults.Select(f => $"<th>{f}</th>")));
        html.Append("<th>Overall detection</th><th>False-positive rate</th></tr></thead><tbody>\n");

        foreach (var d in report.Detectors.OrderBy(d => d.DetectorName == DetectorEvaluator.CombinedName))
        {
            var rowClass = d.DetectorName == DetectorEvaluator.CombinedName ? " class=\"total\"" : "";
            html.Append($"<tr{rowClass}><td>{E(d.DetectorName)}</td>");
            html.Append(string.Concat(d.Faults.Select(f => $"<td>{FaultCell(f)}</td>")));
            html.Append($"<td class=\"num\">{d.OverallDetectionRate.ToString("P0", Invariant)}</td><td class=\"num\">{d.FalsePositiveRate.ToString("P3", Invariant)}</td></tr>\n");
        }

        html.Append($"""
            </tbody></table>
            <p class="muted">Cells show faults detected / fault episodes and the mean time from onset to the first alarm.
            An alarm is a {report.AlarmSeverity} or higher anomaly on a sensor the fault physically affects. The false-positive
            rate is the share of healthy engine-minutes with at least one alarm.</p>
            </section>
            """);
    }

    private static void AppendMethod(StringBuilder html, AnalysisResult result)
    {
        var o = result.Options;
        html.Append($"""
            <section class="method">
            <h2>Method</h2>
            <ul>
            <li><strong>Detection:</strong> rolling z-score (window {o.ZScoreWindow} min, |z| &gt; {F(o.ZScoreThreshold)}), ML.NET IID spike detection,
            and static warning/critical limits; results merged per engine, sensor and minute.</li>
            <li><strong>Health score:</strong> 100 − anomaly penalty (max 50) − limit penalty (max 50) − trend penalty (max 30), clamped to 0–100;
            {HealthScoreCalculator.GoodFrom}+ good, {HealthScoreCalculator.DegradedFrom}–{HealthScoreCalculator.GoodFrom - 1} degraded, below {HealthScoreCalculator.DegradedFrom} poor.</li>
            <li><strong>Prediction:</strong> load-compensated linear regression over the last {o.RecentWindow.TotalHours:0} h, projected to the
            critical limit at the worst load seen; fits with R² &lt; {F(o.MinRSquared)} are hidden.</li>
            </ul>
            </section>
            """);
    }

    private static string Badge(HealthScore health) =>
        $"<span class=\"badge {health.Band.ToString().ToLowerInvariant()}\">{health.Value} · {health.Band}</span>";

    private static string FaultCell(FaultEvaluation f)
    {
        if (f.Episodes == 0)
        {
            return "—";
        }

        var delay = f.MeanTimeToDetection switch
        {
            null => "",
            { TotalHours: >= 1 } t => $" · {t.TotalHours.ToString("0.0", Invariant)} h",
            { } t => $" · {t.TotalMinutes.ToString("0", Invariant)} min",
        };
        return $"{f.Detected}/{f.Episodes}{delay}";
    }

    // Engine ids are free text; anchors need a predictable alphabet.
    private static string Slug(string text) => Regex.Replace(text.ToLowerInvariant(), "[^a-z0-9-]", "-");

    private static string E(string text) => WebUtility.HtmlEncode(text);

    private static string F(double value) => value.ToString("0.##", Invariant);

    private static string D(DateTime value) => value.ToString("yyyy-MM-dd HH:mm", Invariant);

    /// <summary>The app logo as inline SVG, so the report stays a single self-contained file.</summary>
    private const string LogoSvg = """
        <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 256 256" width="44" height="44" aria-hidden="true" focusable="false"><defs><linearGradient id="ehm-logo-bg" gradientUnits="userSpaceOnUse" x1="0" y1="8" x2="0" y2="248"><stop offset="0" stop-color="#FFFFFF"/><stop offset="1" stop-color="#EEF2F6"/></linearGradient></defs><rect x="8" y="8" width="240" height="240" rx="52" fill="url(#ehm-logo-bg)" stroke="#D5DCE4" stroke-width="4"/><path d="M 200.02 111.00 L 221.10 115.00 L 221.10 141.00 L 200.02 145.00 L 190.95 166.91 L 203.02 184.64 L 184.64 203.02 L 166.91 190.95 L 145.00 200.02 L 141.00 221.10 L 115.00 221.10 L 111.00 200.02 L 89.09 190.95 L 71.36 203.02 L 52.98 184.64 L 65.05 166.91 L 55.98 145.00 L 34.90 141.00 L 34.90 115.00 L 55.98 111.00 L 65.05 89.09 L 52.98 71.36 L 71.36 52.98 L 89.09 65.05 L 111.00 55.98 L 115.00 34.90 L 141.00 34.90 L 145.00 55.98 L 166.91 65.05 L 184.64 52.98 L 203.02 71.36 L 190.95 89.09 Z" fill="#1F4E79"/><circle cx="128" cy="128" r="56" fill="url(#ehm-logo-bg)"/><polyline points="30,128 84,128 102,92 126,170 148,104 162,128 226,128" fill="none" stroke="url(#ehm-logo-bg)" stroke-width="30" stroke-linecap="round" stroke-linejoin="round"/><polyline points="30,128 84,128 102,92 126,170 148,104 162,128 226,128" fill="none" stroke="#2E9E44" stroke-width="15" stroke-linecap="round" stroke-linejoin="round"/></svg>
        """;

    private const string Css = """
        body { font: 15px/1.5 "Segoe UI", system-ui, sans-serif; color: #212529; background: #f8f9fb; margin: 0; padding: 24px; }
        header, section { max-width: 1100px; margin: 0 auto 20px; background: #fff; border: 1px solid #dee2e8; border-radius: 8px; padding: 20px 24px; }
        h1 { margin: 0 0 4px; font-size: 26px; display: flex; align-items: center; gap: 12px; } h2 { margin: 0 0 8px; font-size: 20px; } h3 { margin: 20px 0 8px; font-size: 16px; }
        h4 { margin: 0 0 6px; font-size: 15px; }
        .meta, .muted { color: #6c757d; } .meta { margin: 0; }
        table { width: 100%; border-collapse: collapse; font-size: 14px; }
        th, td { text-align: left; padding: 6px 8px; border-bottom: 1px solid #e9ecef; vertical-align: top; }
        th { background: #f8f9fb; font-weight: 600; } td.num { text-align: right; font-variant-numeric: tabular-nums; }
        tr.total td { font-weight: 600; }
        a { color: #1f4e79; }
        .badge { display: inline-block; padding: 1px 10px; border-radius: 12px; color: #fff; font-size: 13px; font-weight: 600; vertical-align: middle; }
        .badge.good { background: #2e7d32; } .badge.degraded { background: #e69100; } .badge.poor { background: #c62828; }
        td.critical { color: #c62828; font-weight: 600; } td.warning { color: #b36b00; font-weight: 600; }
        .card { border: 1px solid #dee2e8; border-left: 4px solid #6c757d; border-radius: 6px; padding: 10px 14px; margin: 0 0 10px; }
        .card.critical { border-left-color: #c62828; } .card.warning { border-left-color: #e69100; }
        .card p { margin: 4px 0; } .card ul, .card ol { margin: 2px 0 6px; }
        .tag { font-weight: 400; font-size: 12px; color: #6c757d; margin-left: 6px; }
        @media print { body { background: #fff; padding: 0; } header, section { border: none; break-inside: avoid-page; } }
        """;
}
