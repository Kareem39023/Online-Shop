using MyForm.Data;
using MyForm.Helpers;
using MyForm.Services;

namespace MyForm.UserControls;

internal sealed class OrderReportControl : AppScreen
{
    private readonly Button export = Theme.Button("Export orders CSV", true, 180);
    private readonly Button cancel = Theme.Button("Cancel export", false, 155);
    private readonly Label status = Theme.Label("Ready", 10, true);
    private readonly ProgressBar bar = new() { Dock = DockStyle.Fill, Height = 18 };
    private readonly CheckBox slow = new() { Text = "Slow demo mode", AutoSize = true };
    private CancellationTokenSource? operation;

    internal OrderReportControl(MainForm main) : base(main, "Order report")
    {
        var layout = new TableLayoutPanel { ColumnCount = 1, RowCount = 3, Dock = DockStyle.Top, AutoSize = true };
        var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top };
        actions.Controls.AddRange([export, cancel, slow]);
        layout.Controls.Add(actions, 0, 0);
        layout.Controls.Add(bar, 0, 1);
        layout.Controls.Add(status, 0, 2);
        Body.Controls.Add(layout);
        cancel.Enabled = false;
        cancel.Click += (_, _) => { operation?.Cancel(); cancel.Enabled = false; Localization.SetFormattedText(status, "Cancelling"); };
        export.Click += (_, _) =>
        {
            using var dialog = new SaveFileDialog { Filter = "CSV (*.csv)|*.csv", DefaultExt = "csv", FileName = $"TechHub-orders-{DateTime.Today:yyyy-MM-dd}.csv" };
            if (dialog.ShowDialog(this) == DialogResult.OK) Main.TrackActivity(ExportAsync(dialog.FileName));
        };
    }

    internal async Task ExportAsync(string path)
    {
        if (operation is not null || Main.CurrentUser is not User actor) return;
        using var current = new CancellationTokenSource();
        operation = current;
        bar.Value = 0;
        export.Enabled = slow.Enabled = false;
        cancel.Enabled = true;
        Localization.SetFormattedText(status, "Preparing report");
        var progress = new Progress<ExportProgress>(p =>
        {
            if (IsDisposed || operation != current || current.IsCancellationRequested) return;
            bar.Value = p.Percent;
            Localization.SetFormattedText(status, "{0} of {1} orders ({2}%)", p.Written, p.Total, p.Percent);
        });
        try
        {
            int count = await Service.ExportOrdersAsync(actor, path, progress, current.Token, slow.Checked ? 700 : 0);
            if (!IsDisposed) { bar.Value = 100; Localization.SetFormattedText(status, "Exported {0} orders to {1}", count, path); }
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested)
        { if (!IsDisposed) Localization.SetFormattedText(status, "Export cancelled"); }
        catch (Exception ex)
        {
            AppLog.Write(ex, "Exporting orders");
            if (!IsDisposed) Localization.SetFormattedText(status, "Export failed: {0}", ex.Message);
        }
        finally
        {
            operation = null;
            if (!IsDisposed) { export.Enabled = slow.Enabled = true; cancel.Enabled = false; }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) operation?.Cancel();
        base.Dispose(disposing);
    }
}
