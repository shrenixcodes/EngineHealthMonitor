using EngineHealth.Core.Analysis;
using EngineHealth.Core.Models;
using ScottPlot;
using ScottPlot.Interactivity.UserActionResponses;
using ScottPlot.WinForms;

namespace EngineHealth.App.Ui;

/// <summary>Builds one ScottPlot chart for a single sensor of a single engine.</summary>
internal static class SensorChartFactory
{
    public static FormsPlot Create(EngineAnalysis engine, Sensor sensor, AnalysisResult result, bool showInfoAnomalies)
    {
        var chart = new FormsPlot { Dock = DockStyle.Top, Height = 250 };

        // Without wheel zoom, the wheel falls through to the scrolling panel behind the charts.
        // Double-click would show a render benchmark. Drag-pan, right-drag zoom and autoscale remain.
        chart.UserInputProcessor.UserActionResponses.RemoveAll(r => r is MouseWheelZoom or DoubleClickBenchmark);

        var plot = chart.Plot;
        plot.Title($"{sensor.DisplayName()} ({sensor.Unit()})", size: 13);
        plot.Axes.DateTimeTicksBottom();

        var xs = engine.Readings.Select(r => r.Timestamp.ToOADate()).ToArray();
        var ys = engine.Readings.Select(r => r.ValueOf(sensor)).ToArray();
        var signal = plot.Add.SignalXY(xs, ys, Theme.ChartLine);
        signal.LineWidth = 1;

        AddLimitLines(plot, result, sensor);
        AddAnomalies(plot, engine, sensor, showInfoAnomalies);
        AddProjection(plot, engine, sensor);

        // One shared legend sits above the charts instead; per-chart legends hide data.
        plot.HideLegend();
        plot.Axes.AutoScale();
        return chart;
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
        var forSensor = engine.Anomalies.Where(a => a.Sensor == sensor).ToList();

        if (showInfo)
        {
            var info = forSensor.Where(a => a.Severity == Severity.Info).ToList();
            if (info.Count > 0)
            {
                plot.Add.Markers(
                    info.Select(a => a.Timestamp.ToOADate()).ToArray(), info.Select(a => a.Value).ToArray(),
                    MarkerShape.FilledCircle, 4, Theme.ChartInfo);
            }
        }

        var alarms = forSensor.Where(a => a.Severity >= Severity.Warning).ToList();
        if (alarms.Count > 0)
        {
            plot.Add.Markers(
                alarms.Select(a => a.Timestamp.ToOADate()).ToArray(), alarms.Select(a => a.Value).ToArray(),
                MarkerShape.FilledCircle, 6, Theme.ChartAnomaly);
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
