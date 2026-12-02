using MyForm.Helpers;
using MyForm.Data;

namespace MyForm.UserControls;

public sealed class MessagesControl : AppScreen
{
    private readonly System.Windows.Forms.Timer searchTimer = new() { Interval = 250 };
    private readonly DataGridView grid = new();
    private readonly TextBox detail = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = Color.White };
    private readonly TextBox reply = new() { Multiline = true, ScrollBars = ScrollBars.Vertical, Width = 400, Height = 100, MaxLength = 4000 };
    private readonly TextBox search = Theme.Input("Search sender, subject, or message");
    private readonly ComboBox status = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 145 };
    private readonly CheckBox unreadOnly = new() { Text = "Unread only", AutoSize = true, Margin = new Padding(6, 12, 8, 4) };
    private bool loading;
    private int queryVersion;
    private int selectionVersion;
    public MessagesControl(MainForm main) : base(main, "Messages inbox", "Review customer questions and send replies through the secure local mail service.")
    {
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, ColumnStyles = { new ColumnStyle(SizeType.Percent, 52), new ColumnStyle(SizeType.Percent, 48) } };
        var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = new Padding(0, 0, 14, 0) };
        left.RowStyles.Add(new RowStyle(SizeType.Absolute, 50)); left.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); left.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        grid.AccessibleName = "Messages table"; grid.Dock = DockStyle.Fill; grid.ReadOnly = true; grid.AllowUserToAddRows = false; grid.AllowUserToDeleteRows = false; grid.AutoGenerateColumns = false; grid.MultiSelect = false; grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect; grid.RowHeadersVisible = false; grid.BackgroundColor = Color.White; grid.BorderStyle = BorderStyle.None;
        grid.EnableHeadersVisualStyles = false; grid.ColumnHeadersDefaultCellStyle.BackColor = Theme.NavyLight; grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.White;
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Id", DataPropertyName = "Id", Visible = false });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Subject", DataPropertyName = "Subject", Width = 200 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "From", DataPropertyName = "SenderName", Width = 130 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Status", DataPropertyName = "Status", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        Theme.AddGridEmptyState(grid);
        grid.SelectionChanged += (_, _) => ShowSelected();
        search.Width = 220; search.MaxLength = 120; search.TextChanged += (_, _) => ScheduleRefresh();
        searchTimer.Tick += (_, _) => { searchTimer.Stop(); RefreshMessages(); };
        status.Items.AddRange(["All messages", "New", "Read", "Unanswered", "Replied"]); Localization.RegisterLocalizedItems(status, "All messages", "New", "Read", "Unanswered", "Replied"); status.SelectedIndex = 0; status.SelectedIndexChanged += (_, _) => RefreshMessages();
        unreadOnly.CheckedChanged += (_, _) => RefreshMessages();
        var filters = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, FlowDirection = FlowDirection.LeftToRight };
        filters.Controls.AddRange([search, status, unreadOnly]);
        var refresh = Theme.Button("Refresh inbox", false, 150); refresh.Click += (_, _) => RefreshMessages();
        left.Controls.Add(filters, 0, 0); left.Controls.Add(grid, 0, 1); left.Controls.Add(refresh, 0, 2);
        var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, BackColor = Color.White, Padding = new Padding(16) };
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 25)); right.RowStyles.Add(new RowStyle(SizeType.Percent, 48)); right.RowStyles.Add(new RowStyle(SizeType.Absolute, 32)); right.RowStyles.Add(new RowStyle(SizeType.Percent, 52)); right.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        right.Controls.Add(Theme.Label("Message details", 13, true), 0, 0); right.Controls.Add(detail, 0, 1); right.Controls.Add(Theme.Label("Reply", 10, true), 0, 2); right.Controls.Add(reply, 0, 3);
        var send = Theme.Button("Send reply", true, 170); send.Click += async (_, _) => await RunBusyAsync(send, SendReplyAsync);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.LeftToRight }; actions.Controls.Add(send); right.Controls.Add(actions, 0, 4);
        layout.Controls.Add(left, 0, 0); layout.Controls.Add(right, 1, 0); Body.Controls.Add(layout); RefreshMessages();
        Disposed += (_, _) => { searchTimer.Stop(); searchTimer.Dispose(); };
    }

    private int? SelectedId() => grid.CurrentRow?.DataBoundItem is CustomerMessage m ? m.Id : null;
    private void ScheduleRefresh()
    {
        Interlocked.Increment(ref queryVersion);
        searchTimer.Stop(); searchTimer.Start();
    }

    private async void RefreshMessages()
    {
        int request = Interlocked.Increment(ref queryVersion);
        User actor = Main.CurrentUser!; string query = search.Text.Trim(); bool unread = unreadOnly.Checked;
        string? filter = status.SelectedItem?.ToString() switch { "New" => "New", "Read" => "Read", "Unanswered" => "Unanswered", "Replied" => "Replied", _ => null };
        loading = true;
        try
        {
            var results = await Task.Run(() => Service.Messages(actor, search: query, status: filter, unreadOnly: unread));
            if (IsDisposed || request != Volatile.Read(ref queryVersion)) return;
            grid.DataSource = results;
        }
        catch (Exception ex) { if (!IsDisposed && request == Volatile.Read(ref queryVersion)) Error(ex); }
        finally { if (!IsDisposed && request == Volatile.Read(ref queryVersion)) loading = false; }
        if (!IsDisposed && request == Volatile.Read(ref queryVersion)) ShowSelected();
    }
    private async void ShowSelected()
    {
        if (loading) return;
        if (SelectedId() is not int id) { detail.Clear(); Interlocked.Increment(ref selectionVersion); return; }
        int request = Interlocked.Increment(ref selectionVersion); User actor = Main.CurrentUser!;
        CustomerMessage? message;
        try
        {
            message = await Task.Run(() =>
            {
                var selected = Service.Messages(actor).FirstOrDefault(x => x.Id == id);
                if (selected?.ReadAt is null && selected is not null) Service.MarkMessageRead(id, actor);
                return selected;
            });
        }
        catch (Exception ex) { if (!IsDisposed && request == Volatile.Read(ref selectionVersion)) Error(ex); return; }
        if (IsDisposed || request != Volatile.Read(ref selectionVersion) || SelectedId() != id || message is null) return;
        Localization.SetFormattedText(detail, "From: {0} <{1}> | Received: {2:g} | Subject: {3} | Status: {4} | {5}",
            message.SenderName, message.SenderEmail, message.Created, message.Subject, Localization.Localized(message.Status), message.Body);
        if (message.ReadAt is null) Main.RebuildAccountHeader();
    }
    private async Task SendReplyAsync()
    {
        if (SelectedId() is not int id) { Notice("Select a message first."); return; }
        try { string text = reply.Text; User actor = Main.CurrentUser!; await Task.Run(async () => await Service.ReplyToMessageAsync(id, text, actor)); reply.Clear(); RefreshMessages(); Notice("Reply sent successfully."); }
        catch (Exception ex) { Error(ex); }
    }
}
