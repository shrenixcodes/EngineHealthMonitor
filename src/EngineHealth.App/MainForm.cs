using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using EngineHealth.App.Ui;
using EngineHealth.Core.Analysis;
using EngineHealth.Core.Data;
using EngineHealth.Core.Evaluation;
using EngineHealth.Core.Models;
using EngineHealth.Core.Reporting;
using EngineHealth.Core.Rules;

namespace EngineHealth.App;

internal sealed class MainForm : Form
{
    private const string AppName = "Engine Health Monitor";

    // Monitored channels first, operating conditions last.
    private static readonly Sensor[] ChartOrder = [.. Sensors.Monitored, Sensor.LoadPercent, Sensor.Rpm];

    private readonly ToolStripMenuItem _openItem = new("&Open CSV…", null, null, Keys.Control | Keys.O);
    private readonly ToolStripMenuItem _generateItem = new("&Generate sample data…", null, null, Keys.Control | Keys.G);
    private readonly ToolStripMenuItem _reloadItem = new("&Re-run analysis", null, null, Keys.F5) { Enabled = false };
    private readonly ToolStripMenuItem _exportItem = new("&Export report…", null, null, Keys.Control | Keys.E) { Enabled = false };
    private readonly ToolStripStatusLabel _status = new("Ready") { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ToolStripProgressBar _progress = new() { Visible = false, Width = 220 };

    private readonly EngineListBox _engineList = new() { Dock = DockStyle.Fill };
    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill, Padding = new Point(14, 5) };

    private readonly Label _engineTitle = new() { AutoSize = true, Font = Theme.Heading, ForeColor = Theme.Text };
    private readonly Label _engineSummary = new() { AutoSize = true, ForeColor = Theme.MutedText, Margin = new Padding(0, 4, 0, 0) };
    private readonly Label _engineOutlook = new() { AutoSize = true, Font = Theme.BodyBold, Margin = new Padding(0, 4, 0, 0) };
    private readonly CheckBox _showInfo = new() { Text = "Show info-level anomalies", AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
    private readonly Panel _chartPanel = new() { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Surface };
    private readonly Label _emptyState = new()
    {
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleCenter,
        ForeColor = Theme.MutedText,
        Font = Theme.Subheading,
        Text = "Open an engine log (File › Open CSV) or generate sample data (File › Generate sample data) to begin.",
    };

    private readonly DataGridView _diagnosisGrid = Theme.CreateGrid();
    private readonly RichTextBox _diagnosisDetail = new()
    {
        Dock = DockStyle.Fill,
        ReadOnly = true,
        BorderStyle = BorderStyle.None,
        BackColor = Theme.Surface,
        Font = Theme.Body,
    };

    private readonly DataGridView _predictionGrid = Theme.CreateGrid();
    private readonly Label _predictionNote = new() { Dock = DockStyle.Top, AutoSize = false, Height = 52, ForeColor = Theme.MutedText, Padding = new Padding(4, 8, 4, 0) };

    private readonly DataGridView _evaluationGrid = Theme.CreateGrid();
    private readonly Label _evaluationNote = new() { Dock = DockStyle.Top, AutoSize = false, Height = 70, ForeColor = Theme.MutedText, Padding = new Padding(4, 8, 4, 0) };

    private IReadOnlyList<SensorReading>? _readings;
    private string? _sourcePath;
    private AnalysisResult? _result;

    public MainForm(string? startupFile = null)
    {
        Text = AppName;
        Font = Theme.Body;
        BackColor = Theme.Background;
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimumSize = new Size(960, 640);
        Size = new Size(1320, 860);
        StartPosition = FormStartPosition.CenterScreen;
        AllowDrop = true;

        BuildLayout();
        WireEvents();
        ShowEmptyState();

        if (startupFile is not null)
        {
            Shown += async (_, _) => await LoadAndAnalyzeAsync(startupFile);
        }
    }

    // ───────────────────────────── Layout ─────────────────────────────

    private void BuildLayout()
    {
        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            FixedPanel = FixedPanel.Panel1,
            SplitterWidth = 6,
            BackColor = Theme.Background,
        };
        split.Panel1.Controls.Add(_engineList);
        split.Panel1.Controls.Add(new Label
        {
            Text = "ENGINES",
            Dock = DockStyle.Top,
            Height = 34,
            Font = Theme.Small,
            ForeColor = Theme.MutedText,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(12, 0, 0, 0),
            BackColor = Theme.Surface,
        });
        split.Panel2.Controls.Add(_tabs);
        split.Panel2.Padding = new Padding(0, 0, 8, 0);

        _tabs.TabPages.Add(BuildDashboardTab());
        _tabs.TabPages.Add(BuildTroubleshootingTab());
        _tabs.TabPages.Add(BuildPredictionsTab());
        _tabs.TabPages.Add(BuildEvaluationTab());

        Controls.Add(split);
        Controls.Add(BuildStatusStrip());
        Controls.Add(BuildMenu());

        // SplitterDistance must be set after the container has its real size.
        Load += (_, _) => split.SplitterDistance = LogicalToDeviceUnits(240);
    }

    private MenuStrip BuildMenu()
    {
        var file = new ToolStripMenuItem("&File");
        file.DropDownItems.AddRange(
        [
            _openItem,
            _generateItem,
            new ToolStripSeparator(),
            _reloadItem,
            _exportItem,
            new ToolStripSeparator(),
            new ToolStripMenuItem("E&xit", null, (_, _) => Close()),
        ]);

        var help = new ToolStripMenuItem("&Help");
        help.DropDownItems.Add(new ToolStripMenuItem("&About", null, (_, _) => ShowAbout()));

        var menu = new MenuStrip { BackColor = Theme.Surface };
        menu.Items.AddRange([file, help]);
        MainMenuStrip = menu;
        return menu;
    }

    private StatusStrip BuildStatusStrip()
    {
        var strip = new StatusStrip { BackColor = Theme.Surface, SizingGrip = false };
        strip.Items.AddRange([_status, _progress]);
        return strip;
    }

    private TabPage BuildDashboardTab()
    {
        var header = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(12, 10, 12, 10),
            BackColor = Theme.Surface,
        };
        header.Controls.AddRange([_engineTitle, _engineSummary, _engineOutlook, BuildChartLegend()]);

        var page = new TabPage("Dashboard") { BackColor = Theme.Surface };
        page.Controls.Add(_chartPanel);
        page.Controls.Add(_emptyState);
        page.Controls.Add(header);
        return page;
    }

    private FlowLayoutPanel BuildChartLegend()
    {
        var legend = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 8, 0, 0) };
        (string Text, ScottPlot.Color Color)[] items =
        [
            ("━  Reading", Theme.ChartLine),
            ("╌  Warning limit", Theme.ChartWarning),
            ("╌  Critical limit", Theme.ChartCritical),
            ("●  Anomaly (warning+)", Theme.ChartAnomaly),
            ("╌  Trend projection", Theme.ChartProjection),
        ];
        foreach (var (text, color) in items)
        {
            legend.Controls.Add(new Label
            {
                Text = text,
                AutoSize = true,
                ForeColor = Color.FromArgb(color.R, color.G, color.B),
                Margin = new Padding(0, 4, 18, 0),
            });
        }

        _showInfo.Margin = new Padding(12, 2, 0, 0);
        legend.Controls.Add(_showInfo);
        return legend;
    }

    private TabPage BuildTroubleshootingTab()
    {
        _diagnosisGrid.Columns.Add("Severity", "Severity");
        _diagnosisGrid.Columns.Add("Finding", "Finding");
        _diagnosisGrid.Columns.Add("Cause", "Likely cause");
        _diagnosisGrid.Columns[0].FillWeight = 18;
        _diagnosisGrid.Columns[1].FillWeight = 42;
        _diagnosisGrid.Columns[2].FillWeight = 40;

        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            SplitterWidth = 6,
            BackColor = Theme.Background,
        };
        split.Panel1.Controls.Add(_diagnosisGrid);
        split.Panel2.Controls.Add(_diagnosisDetail);
        split.Panel2.Padding = new Padding(12);
        split.Panel2.BackColor = Theme.Surface;
        Load += (_, _) => split.SplitterDistance = split.Height * 2 / 5;

        var page = new TabPage("Troubleshooting") { BackColor = Theme.Surface };
        page.Controls.Add(split);
        return page;
    }

    private TabPage BuildPredictionsTab()
    {
        (string Name, float Weight)[] columns =
        [
            ("Engine", 60), ("Sensor", 150), ("Hours to critical", 85), ("Projected crossing", 130),
            ("Now (worst load)", 100), ("Critical limit", 85), ("Trend", 100), ("R²", 45), ("Confidence", 75),
        ];
        foreach (var (name, weight) in columns)
        {
            _predictionGrid.Columns.Add(name, name);
            _predictionGrid.Columns[name]!.FillWeight = weight;
        }

        _predictionNote.Text =
            "Fleet-wide view, soonest first. Each line is a load-compensated linear fit over the last 24 h, projected at the " +
            "worst load seen in that window. Fits with R² below 0.5 are hidden. Double-click a row to open that engine's charts.";

        var page = new TabPage("Predictions") { BackColor = Theme.Surface };
        page.Controls.Add(_predictionGrid);
        page.Controls.Add(_predictionNote);
        return page;
    }

    private TabPage BuildEvaluationTab()
    {
        _evaluationGrid.Columns.Add("Detector", "Detector");
        foreach (var fault in Enum.GetValues<FaultType>().Where(f => f != FaultType.None))
        {
            _evaluationGrid.Columns.Add(fault.ToString(), fault.ToString());
        }

        _evaluationGrid.Columns.Add("Overall", "Overall detection");
        _evaluationGrid.Columns.Add("Fpr", "False-positive rate");
        _evaluationNote.Text =
            "Scored against the FaultLabel column (ground truth from the generator; detection never reads it). " +
            "Each cell: faults detected / fault episodes, then the mean time from fault onset to the first alarm. " +
            "An alarm is a Warning or Critical anomaly on a sensor that fault physically affects. " +
            "False-positive rate = share of healthy engine-minutes with at least one alarm.";

        var page = new TabPage("Evaluation") { BackColor = Theme.Surface };
        page.Controls.Add(_evaluationGrid);
        page.Controls.Add(_evaluationNote);
        return page;
    }

    private void WireEvents()
    {
        _openItem.Click += async (_, _) => await OpenCsvAsync();
        _generateItem.Click += async (_, _) => await GenerateSampleDataAsync();
        _reloadItem.Click += async (_, _) => await RunGuardedAsync(AnalyzeAsync);
        _exportItem.Click += async (_, _) => await ExportReportAsync();
        _engineList.SelectedIndexChanged += (_, _) => ShowSelectedEngine();
        _showInfo.CheckedChanged += (_, _) => RenderCharts();
        _diagnosisGrid.SelectionChanged += (_, _) => ShowSelectedDiagnosis();
        _predictionGrid.CellDoubleClick += (_, e) => OpenPredictionRow(e.RowIndex);

        DragEnter += (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] { Length: 1 } files && files[0].EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
            {
                e.Effect = DragDropEffects.Copy;
            }
        };
        DragDrop += async (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] { Length: 1 } files)
            {
                await LoadAndAnalyzeAsync(files[0]);
            }
        };
    }

    // ──────────────────────────── Commands ────────────────────────────

    private async Task OpenCsvAsync()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Open engine sensor log",
            Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
            InitialDirectory = FindDataDirectory(),
        };

        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            await LoadAndAnalyzeAsync(dialog.FileName);
        }
    }

    private async Task GenerateSampleDataAsync()
    {
        using var options = new GenerateDataDialog();
        if (options.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        using var save = new SaveFileDialog
        {
            Title = "Save generated log as",
            Filter = "CSV files (*.csv)|*.csv",
            FileName = options.SuggestedFileName,
            InitialDirectory = FindDataDirectory(),
        };
        if (save.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        var generatorOptions = options.Options;
        var path = save.FileName;
        var generated = await RunGuardedAsync(async () =>
        {
            SetBusy($"Generating {generatorOptions.EngineCount} engines × {generatorOptions.Days} days…");
            await Task.Run(() => SensorCsv.Write(path, SyntheticDataGenerator.Generate(generatorOptions).Readings));
        });

        if (generated)
        {
            await LoadAndAnalyzeAsync(path);
        }
    }

    private async Task ExportReportAsync()
    {
        if (_result is not { } result)
        {
            return;
        }

        using var dialog = new FolderBrowserDialog
        {
            Description = "Choose a folder for engine-health-report.html and anomalies.csv",
            UseDescriptionForTitle = true,
            InitialDirectory = Path.GetDirectoryName(_sourcePath) ?? "",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        var htmlPath = Path.Combine(dialog.SelectedPath, "engine-health-report.html");
        var csvPath = Path.Combine(dialog.SelectedPath, "anomalies.csv");
        var sourceName = Path.GetFileName(_sourcePath) ?? "engine log";

        var exported = await RunGuardedAsync(async () =>
        {
            SetBusy("Writing report…");
            await Task.Run(() =>
            {
                HtmlReportWriter.Write(htmlPath, result, sourceName, DateTime.Now);
                AnomalyCsvWriter.Write(csvPath, result.AllAnomalies);
            });
        });

        if (exported && MessageBox.Show(this, $"Report saved:\n\n{htmlPath}\n{csvPath}\n\nOpen the report now?", AppName,
                MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
        {
            Process.Start(new ProcessStartInfo(htmlPath) { UseShellExecute = true });
        }

        _status.Text = $"Report written to {dialog.SelectedPath}";
    }

    private Task LoadAndAnalyzeAsync(string path) => RunGuardedAsync(async () =>
    {
        SetBusy($"Loading {Path.GetFileName(path)}…");
        IReadOnlyList<SensorReading> readings;
        try
        {
            readings = await Task.Run(() => SensorCsv.Read(path));
        }
        catch (SensorLogFormatException ex)
        {
            ShowError("This file could not be read as an engine log.", $"{Path.GetFileName(path)}\n\n{ex.Message}");
            return;
        }

        if (readings.Count == 0)
        {
            ShowError("This file contains no readings.", $"{Path.GetFileName(path)} has a header row but no data rows.");
            return;
        }

        _readings = readings;
        _sourcePath = path;
        await AnalyzeAsync();
    });

    private async Task AnalyzeAsync()
    {
        if (_readings is not { } readings)
        {
            return;
        }

        // Config is re-read on every run, so edits to the rules folder apply on F5.
        var limits = ConfigFiles.LoadLimits();
        var rules = ConfigFiles.LoadRules();

        var progress = new Progress<AnalysisProgress>(p =>
        {
            _status.Text = $"{p.Stage}…";
            _progress.Value = Math.Clamp((int)(p.Fraction * 100), 0, 100);
        });

        SetBusy("Analysing…");
        var result = await Task.Run(() => new EngineAnalyzer(limits, rules).Analyze(readings, progress));
        ShowResult(result);
    }

    /// <summary>Runs a command with the UI locked, turning expected failures into friendly dialogs.</summary>
    private async Task<bool> RunGuardedAsync(Func<Task> action)
    {
        try
        {
            await action();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowError("A file could not be read or written.", ex.Message);
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException)
        {
            ShowError("The configuration in the rules folder is not valid.", $"{ConfigFiles.RulesDirectory}\n\n{ex.Message}");
        }
        finally
        {
            SetIdle();
        }

        return false;
    }

    // ───────────────────────────── Views ──────────────────────────────

    private void ShowResult(AnalysisResult result)
    {
        var previousEngine = _engineList.SelectedEngine?.EngineId;
        _result = result;
        _reloadItem.Enabled = true;

        Text = $"{AppName} — {Path.GetFileName(_sourcePath)}";
        _engineList.BeginUpdate();
        _engineList.Items.Clear();
        _engineList.Items.AddRange([.. result.Engines]);
        _engineList.EndUpdate();

        FillPredictions(result);
        FillEvaluation(result.Evaluation);

        var select = result.Engines.ToList().FindIndex(e => e.EngineId == previousEngine);
        _engineList.SelectedIndex = select >= 0 ? select : 0;
        _engineList.Focus();

        var alarms = result.AllAnomalies.Count(a => a.Severity >= Severity.Warning);
        _status.Text = $"{result.Engines.Count} engines · {_readings!.Count:N0} readings · {alarms:N0} alarms · " +
                       $"{result.Engines.Sum(e => e.Diagnoses.Count)} findings · {result.Engines.Sum(e => e.Predictions.Count)} predictions";
    }

    private void ShowSelectedEngine()
    {
        if (_engineList.SelectedEngine is not { } engine)
        {
            return;
        }

        var health = engine.Health;
        var alarms = engine.Anomalies.Count(a => a.Severity >= Severity.Warning);
        _engineTitle.Text = $"{engine.EngineId}   ·   Health {health.Value}/100 ({health.Band})";
        _engineTitle.ForeColor = Theme.ForBand(health.Band);
        _engineSummary.Text =
            $"{engine.Readings[0].Timestamp:yyyy-MM-dd HH:mm} → {engine.Readings[^1].Timestamp:yyyy-MM-dd HH:mm}  ·  " +
            $"{engine.Anomalies.Count:N0} anomalies ({alarms:N0} warning or critical)  ·  " +
            $"penalties: anomalies {health.AnomalyPenalty:0.#}, limits {health.LimitPenalty:0.#}, trend {health.TrendPenalty:0.#}";

        var soonest = engine.Predictions.FirstOrDefault();
        _engineOutlook.Text = soonest?.Summary ?? "No sensor is trending towards a critical limit.";
        _engineOutlook.ForeColor = soonest is null ? Theme.Good : soonest.HoursToCritical < 48 ? Theme.Poor : Theme.Degraded;

        RenderCharts();
        FillDiagnoses(engine);
    }

    private void RenderCharts()
    {
        if (_engineList.SelectedEngine is not { } engine || _result is null)
        {
            return;
        }

        var scroll = _chartPanel.AutoScrollPosition;
        _chartPanel.SuspendLayout();
        foreach (Control old in _chartPanel.Controls)
        {
            old.Dispose();
        }

        _chartPanel.Controls.Clear();

        // Dock=Top stacks the most recently added control on top, so add in reverse.
        foreach (var sensor in ChartOrder.Reverse())
        {
            _chartPanel.Controls.Add(SensorChartFactory.Create(engine, sensor, _result, _showInfo.Checked));
        }

        _chartPanel.ResumeLayout();
        _chartPanel.AutoScrollPosition = new Point(-scroll.X, -scroll.Y);
        _emptyState.Visible = false;
        _chartPanel.Visible = true;
    }

    private void FillDiagnoses(EngineAnalysis engine)
    {
        _diagnosisGrid.Rows.Clear();
        foreach (var diagnosis in engine.Diagnoses)
        {
            var row = _diagnosisGrid.Rows.Add(diagnosis.Rule.Severity, diagnosis.Rule.Title, diagnosis.Rule.LikelyCause);
            _diagnosisGrid.Rows[row].Tag = diagnosis;
            var severityColor = Theme.ForSeverity(diagnosis.Rule.Severity);
            _diagnosisGrid.Rows[row].Cells[0].Style.ForeColor = severityColor;
            _diagnosisGrid.Rows[row].Cells[0].Style.SelectionForeColor = severityColor;
            _diagnosisGrid.Rows[row].Cells[0].Style.Font = Theme.BodyBold;
        }

        if (engine.Diagnoses.Count == 0)
        {
            _diagnosisDetail.Clear();
            AppendDetail($"No troubleshooting rule matches {engine.EngineId}.\n", Theme.Subheading, Theme.Good);
            AppendDetail("Nothing points to a developing fault. Rules are read from rules/troubleshooting.json; " +
                         "edit it and press F5 to re-run.", Theme.Body, Theme.MutedText);
            return;
        }

        _diagnosisGrid.ClearSelection();
        _diagnosisGrid.Rows[0].Selected = true;
        ShowSelectedDiagnosis();
    }

    private void ShowSelectedDiagnosis()
    {
        if (_diagnosisGrid.SelectedRows.Count == 0 || _diagnosisGrid.SelectedRows[0].Tag is not Diagnosis diagnosis)
        {
            return;
        }

        var rule = diagnosis.Rule;
        _diagnosisDetail.Clear();
        AppendDetail($"{rule.Title}\n", Theme.Heading, Theme.Text);
        AppendDetail($"{rule.Severity} · rule {rule.Id}\n\n", Theme.BodyBold, Theme.ForSeverity(rule.Severity));
        AppendDetail("Likely cause\n", Theme.Subheading, Theme.Text);
        AppendDetail($"{rule.LikelyCause}\n\n", Theme.Body, Theme.Text);
        AppendDetail("Why this matched\n", Theme.Subheading, Theme.Text);
        foreach (var evidence in diagnosis.Evidence)
        {
            AppendDetail($"  •  {evidence}\n", Theme.Body, Theme.Text);
        }

        AppendDetail("\nRecommended checks, in order\n", Theme.Subheading, Theme.Text);
        for (var i = 0; i < rule.Checks.Count; i++)
        {
            AppendDetail($"  {i + 1}.  {rule.Checks[i]}\n", Theme.Body, Theme.Text);
        }

        _diagnosisDetail.SelectionStart = 0;
        _diagnosisDetail.ScrollToCaret();
    }

    private void AppendDetail(string text, Font font, Color color)
    {
        _diagnosisDetail.SelectionStart = _diagnosisDetail.TextLength;
        _diagnosisDetail.SelectionFont = font;
        _diagnosisDetail.SelectionColor = color;
        _diagnosisDetail.AppendText(text);
    }

    private void FillPredictions(AnalysisResult result)
    {
        _predictionGrid.Rows.Clear();
        var predictions = result.Engines.SelectMany(e => e.Predictions).OrderBy(p => p.HoursToCritical);
        foreach (var p in predictions)
        {
            var unit = p.Sensor.Unit();
            var row = _predictionGrid.Rows.Add(
                p.EngineId,
                p.Sensor.DisplayName(),
                p.AlreadyCritical ? "past critical" : $"~{p.HoursToCritical:0} h",
                p.AlreadyCritical ? "—" : $"{p.EstimatedCriticalAt:yyyy-MM-dd HH:mm}",
                $"{p.CurrentValue:0.##} {unit}",
                $"{p.CriticalLimit:0.##} {unit}",
                $"{p.Trend.SlopePerHour:+0.###;-0.###} {unit}/h",
                $"{p.Trend.RSquared:0.00}",
                p.Confidence);
            _predictionGrid.Rows[row].Tag = p.EngineId;
            var urgency = p.HoursToCritical < 48 ? Theme.Poor : p.HoursToCritical < 168 ? Theme.Degraded : Theme.Text;
            var hoursCell = _predictionGrid.Rows[row].Cells["Hours to critical"];
            hoursCell.Style.ForeColor = hoursCell.Style.SelectionForeColor = urgency;
            hoursCell.Style.Font = Theme.BodyBold;
        }

        _predictionGrid.ClearSelection();
    }

    private void OpenPredictionRow(int rowIndex)
    {
        if (rowIndex < 0 || _predictionGrid.Rows[rowIndex].Tag is not string engineId || _result is null)
        {
            return;
        }

        _engineList.SelectedIndex = _result.Engines.ToList().FindIndex(e => e.EngineId == engineId);
        _tabs.SelectedIndex = 0;
    }

    private void FillEvaluation(EvaluationReport report)
    {
        _evaluationGrid.Rows.Clear();
        if (!report.HasLabels)
        {
            _evaluationNote.Text = "This log has no FaultLabel ground truth (or no labelled faults), so detector accuracy can't be scored. " +
                                   "Generate sample data to see the evaluation.";
            return;
        }

        foreach (var detector in report.Detectors.OrderBy(d => d.DetectorName == DetectorEvaluator.CombinedName))
        {
            var cells = new List<object> { detector.DetectorName };
            cells.AddRange(detector.Faults.Select(FormatFault));
            cells.Add($"{detector.OverallDetectionRate:P0}");
            cells.Add($"{detector.FalsePositiveRate:P3}");
            var row = _evaluationGrid.Rows.Add([.. cells]);
            if (detector.DetectorName == DetectorEvaluator.CombinedName)
            {
                _evaluationGrid.Rows[row].DefaultCellStyle.Font = Theme.BodyBold;
            }
        }

        _evaluationGrid.ClearSelection();
    }

    private static string FormatFault(FaultEvaluation f)
    {
        if (f.Episodes == 0)
        {
            return "—";
        }

        var delay = f.MeanTimeToDetection switch
        {
            null => "",
            { TotalHours: >= 1 } t => $" · {t.TotalHours:0.0} h",
            { } t => $" · {t.TotalMinutes:0} min",
        };
        return $"{f.Detected}/{f.Episodes}{delay}";
    }

    private void ShowEmptyState()
    {
        _engineTitle.Text = "No log loaded";
        _engineTitle.ForeColor = Theme.MutedText;
        _engineSummary.Text = "";
        _engineOutlook.Text = "";
        _chartPanel.Visible = false;
        _emptyState.Visible = true;
    }

    // ───────────────────────────── Helpers ────────────────────────────

    private void SetBusy(string message)
    {
        _status.Text = message;
        _progress.Value = 0;
        _progress.Visible = true;
        _openItem.Enabled = _generateItem.Enabled = _reloadItem.Enabled = _exportItem.Enabled = false;
        UseWaitCursor = true;
    }

    private void SetIdle()
    {
        _progress.Visible = false;
        _openItem.Enabled = _generateItem.Enabled = true;
        _reloadItem.Enabled = _readings is not null;
        _exportItem.Enabled = _result is not null;
        UseWaitCursor = false;
        if (_result is null)
        {
            _status.Text = "Ready";
        }
    }

    private void ShowError(string headline, string details) =>
        MessageBox.Show(this, $"{headline}\n\n{details}", AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);

    private void ShowAbout()
    {
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";
        MessageBox.Show(this,
            $"{AppName} {version}\n\n" +
            "Detects anomalies in diesel genset sensor logs, suggests troubleshooting steps and estimates " +
            "time-to-critical from degradation trends.\n\n" +
            "C# / .NET 8 · WinForms · ScottPlot · ML.NET · CsvHelper\n\n" +
            $"Rules folder: {ConfigFiles.RulesDirectory}",
            $"About {AppName}", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    /// <summary>The repo's data folder when running from a build tree, otherwise Documents.</summary>
    private static string FindDataDirectory()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "data");
            if (Directory.Exists(candidate) && Directory.EnumerateFiles(candidate, "*.csv").Any())
            {
                return candidate;
            }
        }

        return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    }
}
