using EngineHealth.Core.Analysis;
using EngineHealth.Core.Models;
using ScottPlot;
using ScottPlot.Interactivity.UserActionResponses;
using ScottPlot.WinForms;

namespace EngineHealth.App.Ui;

/// <summary>A built chart plus its info-level markers, which can be toggled without rebuilding.</summary>
internal sealed record SensorChart(FormsPlot Chart, ScottPlot.Plottables.Markers? InfoMarkers);

/// <summary>Builds one ScottPlot chart for a single sensor of a single engine.</summary>
internal static class SensorChartFactory
{
    /// <param name="xs">The engine's reading timestamps as OADates, shared by every sensor chart.</param>
    public static SensorChart Create(EngineAnalysis engine, Sensor sensor, AnalysisResult result, double[] xs, bool showInfoAnomalies)
    {
        var chart = new FormsPlot { Dock = DockStyle.Top, Height = 250 };

        // Without wheel zoom, the wheel falls through to the scrolling panel behind the charts.
        // Double-click would show a render benchmark. Drag-pan, right-drag zoom and autoscale remain.
        chart.UserInputProcessor.UserActionResponses.RemoveAll(r => r is MouseWheelZoom or DoubleClickBenchmark);

        var plot = chart.Plot;
        plot.Title($"{sensor.DisplayName()} ({sensor.Unit()})", size: 13);
        plot.Axes.DateTimeTicksBottom();

        var ys = engine.Readings.Select(r => r.ValueOf(sensor)).ToArray();
        var signal = plot.Add.SignalXY(xs, ys, Theme.ChartLine);
        signal.LineWidth = 1;

        AddLimitLines(plot, result, sensor);
        var infoMarkers = AddAnomalies(plot, engine, sensor, showInfoAnomalies);
        AddProjection(plot, engine, sensor);

        // One shared legend sits above the charts instead; per-chart legends hide data.
        plot.HideLegend();
        plot.Axes.AutoScale();
        return new SensorChart(chart, infoMarkers);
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

    private static ScottPlot.Plottables.Markers? AddAnomalies(Plot plot, EngineAnalysis engine, Sensor sensor, bool showInfo)
    {
        var forSensor = engine.Anomalies.Where(a => a.Sensor == sensor).ToList();

        // Always added so the info checkbox only flips visibility instead of rebuilding charts.
        ScottPlot.Plottables.Markers? infoMarkers = null;
        var info = forSensor.Where(a => a.Severity == Severity.Info).ToList();
        if (info.Count > 0)
        {
            infoMarkers = plot.Add.Markers(
                info.Select(a => a.Timestamp.ToOADate()).ToArray(), info.Select(a => a.Value).ToArray(),
                MarkerShape.FilledCircle, 4, Theme.ChartInfo);
            infoMarkers.IsVisible = showInfo;
        }

        var alarms = forSensor.Where(a => a.Severity >= Severity.Warning).ToList();
        if (alarms.Count > 0)
        {
            plot.Add.Markers(
                alarms.Select(a => a.Timestamp.ToOADate()).ToArray(), alarms.Select(a => a.Value).ToArray(),
                MarkerShape.FilledCircle, 6, Theme.ChartAnomaly);
        }

        return infoMarkers;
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
