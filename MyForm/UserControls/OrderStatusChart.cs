using System.Drawing.Drawing2D;
using MyForm.Helpers;

namespace MyForm.UserControls;

// GDI+ horizontal bar chart of real order counts per status.
internal sealed class OrderStatusChart : Control
{
    private static readonly string[] Statuses = ["Pending", "Confirmed", "Processing", "Shipped", "Completed", "Cancelled"];
    private IReadOnlyDictionary<string, int> counts = new Dictionary<string, int>();

    internal OrderStatusChart()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        Height = 290;
        Dock = DockStyle.Top;
    }

    internal void SetData(IReadOnlyDictionary<string, int> data)
    {
        counts = data;
        Invalidate(); // Repaint with the new values.
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        bool rtl = Localization.IsRightToLeft;

        using var titleFont = new Font("Segoe UI", 12F, FontStyle.Bold);
        using var font = new Font("Segoe UI", 9F);
        using var textBrush = new SolidBrush(Theme.Text);
        using var barBrush = new SolidBrush(Theme.Blue);
        using var trackBrush = new SolidBrush(Theme.Border);
        using var format = new StringFormat { LineAlignment = StringAlignment.Center };
        if (rtl) format.FormatFlags = StringFormatFlags.DirectionRightToLeft;

        int Scale(int value) => LogicalToDeviceUnits(value);
        g.DrawString(Localization.Translate("Orders by status"), titleFont, textBrush,
            new RectangleF(0, Scale(8), Width, Scale(30)), format);

        int labelWidth = Scale(120), valueWidth = Scale(60);
        int barArea = Math.Min(Scale(520), Width - labelWidth - valueWidth);
        if (barArea <= 0) return;
        int max = Math.Max(1, counts.Values.DefaultIfEmpty(0).Max());

        for (int i = 0; i < Statuses.Length; i++)
        {
            int count = counts.GetValueOrDefault(Statuses[i]);
            int y = Scale(48) + i * Scale(38);
            int barWidth = (int)((long)barArea * count / max);
            // Mirror the layout for Arabic.
            int labelX = rtl ? Width - labelWidth : 0;
            int trackX = rtl ? Width - labelWidth - barArea : labelWidth;
            int barX = rtl ? trackX + barArea - barWidth : trackX;
            int valueX = rtl ? trackX - valueWidth : trackX + barArea;

            g.DrawString(Localization.Translate(Statuses[i]), font, textBrush,
                new RectangleF(labelX, y, labelWidth, Scale(24)), format);
            g.FillRectangle(trackBrush, trackX, y + Scale(4), barArea, Scale(16));
            if (barWidth > 0) g.FillRectangle(barBrush, barX, y + Scale(4), barWidth, Scale(16));
            g.DrawString(count.ToString(), font, textBrush,
                new RectangleF(valueX + Scale(6), y, valueWidth - Scale(6), Scale(24)), format);
        }
    }
}
