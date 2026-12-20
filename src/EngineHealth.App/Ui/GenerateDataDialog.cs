using EngineHealth.Core.Data;

namespace EngineHealth.App.Ui;

/// <summary>Asks for fleet size, duration and seed for the synthetic data generator.</summary>
internal sealed class GenerateDataDialog : Form
{
    private readonly NumericUpDown _engines = new() { Minimum = 1, Maximum = 20, Value = 5 };
    private readonly NumericUpDown _days = new() { Minimum = 1, Maximum = 60, Value = 14 };
    private readonly NumericUpDown _seed = new() { Minimum = 0, Maximum = int.MaxValue, Value = 42 };

    public GenerateDataDialog()
    {
        Text = "Generate sample data";
        Icon = AppIcon.Value ?? Icon;
        Font = Theme.Body;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(16);

        var layout = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 140));

        var intro = new Label
        {
            Text = "Creates one reading per operating minute per engine, with a daily load\n" +
                   "cycle and randomly placed faults. The same seed always gives the same file.",
            AutoSize = true,
            ForeColor = Theme.MutedText,
            Margin = new Padding(0, 0, 0, 12),
        };
        layout.Controls.Add(intro, 0, 0);
        layout.SetColumnSpan(intro, 2);

        AddRow(layout, "Engines", _engines, 1);
        AddRow(layout, "Duration (days)", _days, 2);
        AddRow(layout, "Random seed", _seed, 3);

        var ok = new Button { Text = "Generate…", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft,
            Dock = DockStyle.Fill,
            AutoSize = true,
            Margin = new Padding(0, 12, 0, 0),
        };
        buttons.Controls.AddRange([cancel, ok]);
        layout.Controls.Add(buttons, 0, 4);
        layout.SetColumnSpan(buttons, 2);

        Controls.Add(layout);
        AcceptButton = ok;
        CancelButton = cancel;
    }

    public GeneratorOptions Options => new()
    {
        EngineCount = (int)_engines.Value,
        Days = (int)_days.Value,
        Seed = (int)_seed.Value,
    };

    public string SuggestedFileName =>
        $"fleet-{(int)_engines.Value}engines-{(int)_days.Value}days-seed{(int)_seed.Value}.csv";

    private static void AddRow(TableLayoutPanel layout, string label, NumericUpDown input, int row)
    {
        layout.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 16, 6) }, 0, row);
        input.Dock = DockStyle.Fill;
        input.TextAlign = HorizontalAlignment.Right;
        layout.Controls.Add(input, 1, row);
    }
}
