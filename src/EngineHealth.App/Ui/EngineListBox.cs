using System.Drawing.Drawing2D;
using EngineHealth.Core.Analysis;

namespace EngineHealth.App.Ui;

/// <summary>Engine list with a colour-coded health badge per row.</summary>
internal sealed class EngineListBox : ListBox
{
    public EngineListBox()
    {
        DrawMode = DrawMode.OwnerDrawFixed;
        ItemHeight = 52;
        BorderStyle = BorderStyle.None;
        IntegralHeight = false;
        BackColor = Theme.Surface;
        Font = Theme.Body;
    }

    public EngineAnalysis? SelectedEngine => SelectedItem as EngineAnalysis;

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0 || Items[e.Index] is not EngineAnalysis engine)
        {
            return;
        }

        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var selected = (e.State & DrawItemState.Selected) != 0;
        using (var background = new SolidBrush(selected ? Theme.Selection : Theme.Surface))
        {
            g.FillRectangle(background, e.Bounds);
        }

        // Score badge on the left.
        var badgeSize = (int)(e.Bounds.Height * 0.68);
        var badge = new Rectangle(e.Bounds.Left + 12, e.Bounds.Top + (e.Bounds.Height - badgeSize) / 2, badgeSize, badgeSize);
        using (var fill = new SolidBrush(Theme.ForBand(engine.Health.Band)))
        {
            g.FillEllipse(fill, badge);
        }

        TextRenderer.DrawText(g, engine.Health.Value.ToString(), Theme.BodyBold, badge, Color.White,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

        var textLeft = badge.Right + 12;
        var title = new Rectangle(textLeft, e.Bounds.Top + 7, e.Bounds.Right - textLeft - 6, 20);
        TextRenderer.DrawText(g, engine.EngineId, Theme.BodyBold, title, Theme.Text, TextFormatFlags.Left | TextFormatFlags.EndEllipsis);

        var findings = engine.Diagnoses.Count switch
        {
            0 => "no findings",
            1 => "1 finding",
            var n => $"{n} findings",
        };
        var subtitle = new Rectangle(textLeft, title.Bottom, title.Width, 18);
        TextRenderer.DrawText(g, $"{engine.Health.Band} · {findings}", Theme.Small, subtitle, Theme.MutedText,
            TextFormatFlags.Left | TextFormatFlags.EndEllipsis);

        using var divider = new Pen(Theme.Border);
        g.DrawLine(divider, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
    }
}
