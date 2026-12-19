using EngineHealth.Core.Health;
using EngineHealth.Core.Models;

namespace EngineHealth.App.Ui;

/// <summary>One place for fonts and colours so every view looks consistent.</summary>
internal static class Theme
{
    public static readonly Font Body = new("Segoe UI", 9.75f);
    public static readonly Font BodyBold = new("Segoe UI Semibold", 9.75f);
    public static readonly Font Small = new("Segoe UI", 8.25f);
    public static readonly Font Heading = new("Segoe UI Semibold", 13f);
    public static readonly Font Subheading = new("Segoe UI Semibold", 10.5f);

    public static readonly Color Background = Color.FromArgb(248, 249, 251);
    public static readonly Color Surface = Color.White;
    public static readonly Color Border = Color.FromArgb(222, 226, 232);
    public static readonly Color Text = Color.FromArgb(33, 37, 41);
    public static readonly Color MutedText = Color.FromArgb(108, 117, 125);
    public static readonly Color Selection = Color.FromArgb(227, 236, 247);

    public static readonly Color Good = Color.FromArgb(46, 125, 50);
    public static readonly Color Degraded = Color.FromArgb(230, 145, 0);
    public static readonly Color Poor = Color.FromArgb(198, 40, 40);

    // Chart colours (ScottPlot uses its own colour type).
    public static readonly ScottPlot.Color ChartLine = ScottPlot.Color.FromHex("#1F4E79");
    public static readonly ScottPlot.Color ChartWarning = ScottPlot.Color.FromHex("#E69100");
    public static readonly ScottPlot.Color ChartCritical = ScottPlot.Color.FromHex("#C62828");
    public static readonly ScottPlot.Color ChartAnomaly = ScottPlot.Color.FromHex("#D32F2F");
    public static readonly ScottPlot.Color ChartInfo = ScottPlot.Color.FromHex("#F0A35E");
    public static readonly ScottPlot.Color ChartProjection = ScottPlot.Color.FromHex("#7B1FA2");

    public static Color ForBand(HealthBand band) => band switch
    {
        HealthBand.Good => Good,
        HealthBand.Degraded => Degraded,
        _ => Poor,
    };

    public static Color ForSeverity(Severity severity) => severity switch
    {
        Severity.Critical => Poor,
        Severity.Warning => Degraded,
        _ => MutedText,
    };

    public static DataGridView CreateGrid()
    {
        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            BackgroundColor = Surface,
            BorderStyle = BorderStyle.None,
            CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
            GridColor = Border,
            EnableHeadersVisualStyles = false,
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize,
            Font = Body,
        };
        grid.ColumnHeadersDefaultCellStyle.BackColor = Background;
        grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = Background;
        grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = Text;
        grid.ColumnHeadersDefaultCellStyle.Font = BodyBold;
        grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(4, 6, 4, 6);
        grid.DefaultCellStyle.Padding = new Padding(4, 3, 4, 3);
        grid.DefaultCellStyle.SelectionBackColor = Selection;
        grid.DefaultCellStyle.SelectionForeColor = Text;
        grid.RowTemplate.Height = 28;
        return grid;
    }
}
