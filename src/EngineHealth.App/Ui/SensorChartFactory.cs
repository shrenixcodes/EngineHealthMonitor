using EngineHealth.Core.Analysis;
using EngineHealth.Core.Models;
using ScottPlot;
using ScottPlot.Interactivity.UserActionResponses;
using ScottPlot.WinForms;

namespace EngineHealth.App.Ui;

/// <summary>
/// Fills ScottPlot charts for one sensor of one engine. The same eight chart controls are reused for
/// every engine, so switching engines never recreates native windows or Skia surfaces.
/// </summary>
internal static class SensorChartFactory
{
    public static FormsPlot CreateEmpty()
    {
        var chart = new FormsPlot { Dock = DockStyle.Top, Height = 250 };

        // Without wheel zoom, the wheel falls through to the scrolling panel behind the charts.
        // Double-click would show a render benchmark. Drag-pan, right-drag zoom and autoscale remain.
        chart.UserInputProcessor.UserActionResponses.RemoveAll(r => r is MouseWheelZoom or DoubleClickBenchmark);
        chart.Plot.Axes.DateTimeTicksBottom();

        // One shared legend sits above the charts instead; per-chart legends hide data.
        chart.Plot.HideLegend();
        return chart;
    }

    /// <param name="xs">The engine's reading timestamps as OADates, shared by every sensor chart.</param>
    public static void Populate(FormsPlot chart, EngineAnalysis engine, Sensor sensor, AnalysisResult result, double[] xs, bool showInfoAnomalies)
    {
        var plot = chart.Plot;
        plot.Clear();
        plot.Title($"{sensor.DisplayName()} ({sensor.Unit()})", size: 13);

        // Readings are stored as float, so float y-values halve the chart's copy of the data.
        var readings = engine.Readings;
        var ys = new float[readings.Count];
        for (var i = 0; i < ys.Length; i++)
        {
            ys[i] = (float)readings[i].ValueOf(sensor);
        }

        var signal = plot.Add.SignalXY(xs, ys, Theme.ChartLine);
        signal.LineWidth = 1;

        // Anti-aliasing a dense 1 px line costs CPU on software rendering for no visible gain.
        signal.LineStyle.AntiAlias = false;

        AddLimitLines(plot, result, sensor);
        AddAnomalies(plot, engine, sensor, showInfoAnomalies);
        AddProjection(plot, engine, sensor);

        plot.Axes.AutoScale();
        chart.Refresh();
    }

    private static void AddLimitLines(Plot plot, AnalysisResult result, Sensor sensor)
    {
        var limit = result.Limits.For(sensor);
        AddLimit(plot, limit.WarningHigh, Theme.ChartWarning);
        AddLimit(plot, limit.WarningLow, Theme.ChartWarning);
        AddLimit(plot, limit.CriticalHigh, Theme.ChartCritical);
        AddLimit(plot, limit.CriticalLow, Theme.ChartCritical);
    }

    private static void AddLimit(Plot plot, double? value, ScottPlot.Color color)
    {
        if (value is { } y)
        {
            plot.Add.HorizontalLine(y, 1.5f, color, LinePattern.Dashed);
        }
    }

    private static void AddAnomalies(Plot plot, EngineAnalysis engine, Sensor sensor, bool showInfo)
    {
        var info = new List<Anomaly>();
        var alarms = new List<Anomaly>();
        foreach (var anomaly in engine.Anomalies)
        {
            if (anomaly.Sensor != sensor)
            {
                continue;
            }

            // Info markers (~5% of points) are only built when asked for.
            if (anomaly.Severity >= Severity.Warning)
            {
                alarms.Add(anomaly);
            }
            else if (showInfo)
            {
                info.Add(anomaly);
            }
        }

        AddMarkers(plot, info, 4, Theme.ChartInfo);
        AddMarkers(plot, alarms, 6, Theme.ChartAnomaly);
    }

    private static void AddMarkers(Plot plot, List<Anomaly> anomalies, float size, ScottPlot.Color color)
    {
        if (anomalies.Count > 0)
        {
            plot.Add.Markers(
                anomalies.Select(a => a.Timestamp.ToOADate()).ToArray(), anomalies.Select(a => a.Value).ToArray(),
                MarkerShape.FilledCircle, size, color);
        }
    }

    private static void AddProjection(Plot plot, EngineAnalysis engine, Sensor sensor)
    {
        if (engine.Predictions.FirstOrDefault(p => p.Sensor == sensor) is not { } prediction)
        {
            return;
        }

        var from = prediction.Trend.WindowStart;
        var to = prediction.AlreadyCritical ? prediction.Trend.WindowEnd : prediction.EstimatedCriticalAt;
        var line = plot.Add.Line(from.ToOADate(), prediction.ProjectedValueAt(from), to.ToOADate(), prediction.ProjectedValueAt(to));
        line.LineColor = Theme.ChartProjection;
        line.LineWidth = 2;
        line.LinePattern = LinePattern.Dashed;
        line.MarkerSize = 0;
    }
}
