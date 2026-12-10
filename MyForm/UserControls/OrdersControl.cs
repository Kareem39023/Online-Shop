using MyForm.Data;
using MyForm.Helpers;

namespace MyForm.UserControls;

public sealed class OrdersControl : AppScreen
{
    private readonly System.Windows.Forms.Timer searchTimer = new() { Interval = 250 };
    private readonly DataGridView grid = new();
    private readonly Label items = Theme.Label("Select an order to see its items.", 10, false, Theme.Muted);
    private readonly TextBox search = Theme.Input("Find order, customer, or email");
    private readonly ComboBox statusFilter = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170 };
    private int refreshVersion;
    private int itemVersion;
    public OrdersControl(MainForm main) : base(main, main.IsAdmin ? "Orders desk" : "My orders", main.IsAdmin ? "Review purchases and update fulfillment status." : "Track your recent TechHub purchases.")
    {
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48)); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 58)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54)); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 42));
        SetupGrid(); grid.SelectionChanged += (_, _) => ShowItems();
        var filters = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = false };
        search.Width = 280; search.MaxLength = 120; search.TextChanged += (_, _) => ScheduleRefresh();
        searchTimer.Tick += (_, _) => { searchTimer.Stop(); RefreshOrders(); };
        statusFilter.Items.AddRange(["All statuses", "Pending", "Confirmed", "Processing", "Shipped", "Completed", "Cancelled"]); Localization.RegisterLocalizedItems(statusFilter, "All statuses", "Pending", "Confirmed", "Processing", "Shipped", "Completed", "Cancelled"); statusFilter.SelectedIndex = 0; statusFilter.SelectedIndexChanged += (_, _) => RefreshOrders();
        filters.Controls.AddRange([search, statusFilter]); layout.Controls.Add(filters, 0, 0); layout.Controls.Add(grid, 0, 1);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight };
        if (main.IsAdmin)
        {
            var status = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 210 };
            status.Items.AddRange(["Pending", "Confirmed", "Processing", "Shipped", "Completed", "Cancelled"]); Localization.RegisterLocalizedItems(status, "Pending", "Confirmed", "Processing", "Shipped", "Completed", "Cancelled"); status.SelectedIndex = 0;
            var update = Theme.Button("Update status", true, 175); update.Click += async (_, _) => await RunBusyAsync(update, async () => { try { if (SelectedId() is int id) { bool mailed = await Service.UpdateOrderStatusAsync(id, status.SelectedItem?.ToString() ?? "Pending", Main.CurrentUser!); RefreshOrders(); if (!mailed) Notice("Order status was saved, but its email could not be sent. Check the local mail service."); } } catch (Exception ex) { Error(ex); } });
            actions.Controls.Add(status); actions.Controls.Add(update);
        }
        var refresh = Theme.Button("Refresh", false, 120); refresh.Click += (_, _) => RefreshOrders(); actions.Controls.Add(refresh);
        var track = Theme.Button("Track an order", false, 140);
        track.Click += (_, _) => Main.ShowTracking((grid.CurrentRow?.DataBoundItem as Order)?.Number);
        actions.Controls.Add(track);
        items.Dock = DockStyle.Fill; items.Padding = new Padding(4, 12, 0, 0);
        layout.Controls.Add(actions, 0, 2); layout.Controls.Add(items, 0, 3); Body.Controls.Add(layout); RefreshOrders();
    }

    private void SetupGrid()
    {
        grid.AccessibleName = "Orders table";
        grid.Dock = DockStyle.Fill; grid.ReadOnly = true; grid.AllowUserToAddRows = false; grid.AllowUserToDeleteRows = false;
        grid.AutoGenerateColumns = false; grid.MultiSelect = false; grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grid.BackgroundColor = Color.White; grid.BorderStyle = BorderStyle.None; grid.RowHeadersVisible = false;
        grid.ColumnHeadersDefaultCellStyle.BackColor = Theme.NavyLight; grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.White;
        grid.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 9, FontStyle.Bold); grid.EnableHeadersVisualStyles = false;
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Id", DataPropertyName = "Id", Visible = false });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Order", DataPropertyName = "Number", Width = 145 });
        if (Main.IsAdmin) grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Customer", DataPropertyName = "Customer", Width = 180 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Placed", DataPropertyName = "Created", Width = 155, DefaultCellStyle = { Format = "g" } });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Total", DataPropertyName = "Total", Width = 130, DefaultCellStyle = { Format = "N2" } });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Status", DataPropertyName = "Status", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        Theme.AddGridEmptyState(grid);
    }
    private void ScheduleRefresh()
    {
        Interlocked.Increment(ref refreshVersion);
        searchTimer.Stop(); searchTimer.Start();
    }
    private async void RefreshOrders()
    {
        int request = Interlocked.Increment(ref refreshVersion);
        User actor = Main.CurrentUser!; string query = search.Text.Trim(); string? selectedStatus = statusFilter.SelectedItem?.ToString();
        try
        {
            var orders = await Task.Run(() => Service.OrdersFor(actor, query, selectedStatus));
            if (IsDisposed || request != Volatile.Read(ref refreshVersion)) return;
            grid.DataSource = orders;
            ShowItems();
        }
        catch (Exception ex) { if (!IsDisposed && request == Volatile.Read(ref refreshVersion)) Error(ex); }
    }
    private int? SelectedId() => grid.CurrentRow?.DataBoundItem is Order order ? order.Id : null;
    private async void ShowItems()
    {
        if (SelectedId() is not int id) { Interlocked.Increment(ref itemVersion); items.Text = "Select an order to see its items."; return; }
        int request = Interlocked.Increment(ref itemVersion); User actor = Main.CurrentUser!;
        try
        {
            var result = await Task.Run(() =>
            {
                var order = Service.OrdersFor(actor).FirstOrDefault(x => x.Id == id);
                var lines = Service.OrderItems(id, actor);
                return (order, lines);
            });
            if (IsDisposed || request != Volatile.Read(ref itemVersion) || SelectedId() != id) return;
            if (result.order is null) { items.Text = "Select an order to see its items."; return; }
            Localization.SetFormattedText(items, "Order {0}: {1}", result.order.Number,
                string.Join("     ", result.lines.Select(x => $"{x.Name} × {x.Quantity}")));
        }
        catch (Exception ex) { if (!IsDisposed && request == Volatile.Read(ref itemVersion)) Error(ex); }
    }
}
