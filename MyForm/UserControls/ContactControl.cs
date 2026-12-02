using MyForm.Helpers;
using MyForm.Data;

namespace MyForm.UserControls;

public sealed class ContactControl : AppScreen
{
    private readonly DataGridView grid = new();
    public ContactControl(MainForm main) : base(main, "Contact support", "Send a note to the TechHub team and follow your previous messages.")
    {
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, ColumnStyles = { new ColumnStyle(SizeType.Percent, 48), new ColumnStyle(SizeType.Percent, 52) } };
        var form = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(18), BackColor = Color.White, Margin = new Padding(0, 0, 14, 0) };
        var subject = Theme.Input("What do you need help with?"); subject.MaxLength = 180; var body = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, Width = 420, Height = 210, Font = Theme.BodyFont, MaxLength = 4000 };
        form.Controls.Add(Theme.Label("New message", 14, true)); form.Controls.Add(Theme.Label("Subject", 9, true, Theme.Muted)); form.Controls.Add(subject); form.Controls.Add(Theme.Label("Message", 9, true, Theme.Muted)); form.Controls.Add(body);
        var send = Theme.Button("Send message", true, 210); send.Click += async (_, _) => await RunBusyAsync(send, async () =>
        {
            try
            {
                User actor = Main.CurrentUser!; string topic = subject.Text; string message = body.Text;
                await Task.Run(async () => await Service.SendMessageAsync(actor, topic, message));
                subject.Clear(); body.Clear(); RefreshMessages(); Notice("Your message was saved to the TechHub inbox.");
            }
            catch (Exception ex) { Error(ex); }
        });
        form.Controls.Add(send);
        grid.AccessibleName = "Support messages table"; grid.Dock = DockStyle.Fill; grid.ReadOnly = true; grid.AllowUserToAddRows = false; grid.AllowUserToDeleteRows = false; grid.AutoGenerateColumns = false; grid.RowHeadersVisible = false; grid.BackgroundColor = Color.White; grid.BorderStyle = BorderStyle.None;
        grid.EnableHeadersVisualStyles = false; grid.ColumnHeadersDefaultCellStyle.BackColor = Theme.NavyLight; grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.White;
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Subject", DataPropertyName = "Subject", Width = 210 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Sent", DataPropertyName = "Created", Width = 130, DefaultCellStyle = { Format = "g" } });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Status", DataPropertyName = "Status", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        Theme.AddGridEmptyState(grid);
        layout.Controls.Add(form, 0, 0); layout.Controls.Add(grid, 1, 0); Body.Controls.Add(layout); RefreshMessages();
    }
    private async void RefreshMessages()
    {
        try
        {
            User actor = Main.CurrentUser!;
            var messages = await Task.Run(() => Service.Messages(actor, includeAll: false, userId: actor.Id));
            if (!IsDisposed) grid.DataSource = messages;
        }
        catch (Exception ex) { if (!IsDisposed) Error(ex); }
    }
}
