using MyForm.Helpers;

namespace MyForm.UserControls;

public sealed class AdminOverviewControl : AppScreen
{
    private readonly Panel metricsPanel = new() { Dock = DockStyle.Top, AutoSize = true, BackColor = Color.Transparent };
    private readonly OrderStatusChart chart = new();
    private bool loading;
    public AdminOverviewControl(MainForm main) : base(main, "Overview", "A live view of the TechHub store and the work that needs attention.")
    {
        var wrap = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = true };
        wrap.Controls.Add(Metric("Active products", "—", "Catalog ready to sell"));
        wrap.Controls.Add(Metric("Customers & admins", "—", "Active accounts"));
        wrap.Controls.Add(Metric("Orders", "—", "All order records"));
        wrap.Controls.Add(Metric("Sales", "—", "Excluding cancelled orders"));
        wrap.Controls.Add(Metric("Low stock", "—", "At or below your threshold"));
        wrap.Controls.Add(Metric("Unread messages", "—", "Customer support inbox"));
        metricsPanel.Controls.Add(wrap);
        Body.Controls.Add(metricsPanel);
        var shortcuts = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(0, 25, 0, 0) };
        var catalog = Theme.Button("Manage catalog", true, 180); catalog.Click += (_, _) => Main.ShowCatalog();
        var ordersButton = Theme.Button("Review orders", false, 180); ordersButton.Click += (_, _) => Main.ShowOrders();
        var inbox = Theme.Button("Open inbox", false, 180); inbox.Click += (_, _) => Main.ShowInbox();
        shortcuts.Controls.AddRange([catalog, ordersButton, inbox]); Body.Controls.Add(shortcuts);
        var refresh = Theme.Button("Refresh overview", false, 180); refresh.Click += async (_, _) => await RefreshMetricsAsync(refresh);
        shortcuts.Controls.Add(refresh);
        Body.Controls.Add(chart);
        chart.BringToFront(); // With DockStyle.Top this places the chart below the other rows.
        Load += async (_, _) => await RefreshMetricsAsync();
    }

    private async Task RefreshMetricsAsync(Button? button = null)
    {
        if (loading || IsDisposed) return;
        loading = true;
        if (button is not null) button.Enabled = false;
        UseWaitCursor = true;
        try
        {
            var user = Main.CurrentUser!;
            var (metrics, statuses) = await Task.Run(() => (Service.GetAdminOverview(user), Service.GetOrderStatusCounts(user)));
            if (IsDisposed) return;
            chart.SetData(statuses);
            SetMetric("Active products", metrics.ActiveProducts.ToString());
            SetMetric("Customers & admins", metrics.ActiveUsers.ToString());
            SetMetric("Orders", metrics.Orders.ToString());
            SetMetric("Sales", Localization.Format("{0:N2} EGP", metrics.Sales));
            SetMetric("Low stock", metrics.LowStock.ToString());
            SetMetric("Unread messages", metrics.UnreadMessages.ToString());
        }
        catch (Exception ex) { if (!IsDisposed) Error(ex); }
        finally
        {
            loading = false;
            if (!IsDisposed) UseWaitCursor = false;
            if (button is not null && !button.IsDisposed) button.Enabled = true;
        }
    }

    private void SetMetric(string title, string value)
    {
        foreach (Panel card in metricsPanel.Controls.OfType<FlowLayoutPanel>().SelectMany(x => x.Controls.OfType<Panel>()))
            if (card.Controls.OfType<Label>().FirstOrDefault(x => x.Text == Localization.Translate(title)) is not null && card.Tag is Label target)
                target.Text = value;
    }

    private static Panel Metric(string title, string value, string note)
    {
        var panel = new Panel { Width = 300, Height = 142, BackColor = Color.White, Margin = new Padding(0, 0, 14, 14), Padding = new Padding(18), BorderStyle = BorderStyle.FixedSingle };
        panel.Controls.Add(new Label { Text = title, AutoSize = true, ForeColor = Theme.Muted, Font = new Font("Segoe UI", 9, FontStyle.Bold), Location = new Point(18, 15) });
        var valueLabel = new Label { Text = value, AutoSize = true, ForeColor = Theme.Text, Font = new Font("Segoe UI", 23, FontStyle.Bold), Location = new Point(18, 41) };
        panel.Tag = valueLabel;
        panel.Controls.Add(valueLabel);
        panel.Controls.Add(new Label { Text = note, AutoSize = true, ForeColor = Theme.Muted, Font = new Font("Segoe UI", 8), Location = new Point(18, 103) });
        return panel;
    }
}
