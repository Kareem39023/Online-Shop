using MyForm.Data;
using MyForm.Helpers;
using MyForm.Services;

namespace MyForm.UserControls;

internal sealed class TrackingControl : AppScreen
{
    private readonly bool serverMode;
    private readonly TextBox host = Theme.Input("Server address");
    private readonly NumericUpDown port = new() { Minimum = 1, Maximum = 65535, Value = TrackingWire.DefaultPort, Width = 90 };
    private readonly TextBox order = Theme.Input("Order number");
    private readonly Button start, stop;
    private readonly Button send = Theme.Button("Request status", true, 155);
    private readonly Label state = Theme.Label("Ready", 10, true);
    private readonly ListBox peers = new() { Dock = DockStyle.Fill };
    private readonly ListBox history = new() { Dock = DockStyle.Fill, HorizontalScrollbar = true };
    private CancellationTokenSource? session;
    private TrackingClient? client;
    private bool connected, sending;

    internal TrackingControl(MainForm main, bool serverMode, string? number = null)
        : base(main, serverMode ? "Tracking server" : "Track an order")
    {
        this.serverMode = serverMode;
        start = Theme.Button(serverMode ? "Start server" : "Connect", true, 125);
        stop = Theme.Button(serverMode ? "Stop server" : "Disconnect", false, 125);
        host.Text = "127.0.0.1";
        host.ReadOnly = serverMode;
        host.Width = 145;
        order.Text = number ?? "";
        order.MaxLength = 64;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 0, AutoScroll = true };
        var connection = Row(Theme.Label("Server address", 9), host, Theme.Label("Port", 9), port);
        AddRow(layout, connection);
        AddRow(layout, Row(start, stop, state));
        if (serverMode)
        {
            AddRow(layout, Theme.Label("Connected clients", 10, true));
            AddRow(layout, peers, 76);
        }
        else AddRow(layout, Row(order, send));
        AddRow(layout, Theme.Label(serverMode ? "Server activity" : "Request history", 10, true));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(history, 0, layout.RowCount++);
        Body.Controls.Add(layout);
        start.Click += (_, _) => Main.TrackActivity(RunSessionAsync());
        stop.Click += (_, _) => { session?.Cancel(); SetState("Stopping"); RefreshButtons(); };
        send.Click += (_, _) => Main.TrackActivity(SendAsync());
        order.TextChanged += (_, _) => RefreshButtons();
        RefreshButtons();
    }

    private static FlowLayoutPanel Row(params Control[] controls)
    {
        var row = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top, WrapContents = true };
        row.Controls.AddRange(controls);
        return row;
    }

    private static void AddRow(TableLayoutPanel layout, Control control, int height = 0)
    {
        layout.RowStyles.Add(height == 0 ? new RowStyle(SizeType.AutoSize) : new RowStyle(SizeType.Absolute, height));
        layout.Controls.Add(control, 0, layout.RowCount++);
    }

    private async Task RunSessionAsync()
    {
        if (session is not null || Main.CurrentUser is not User actor) return;
        using var current = new CancellationTokenSource();
        session = current;
        RefreshButtons();
        string address = host.Text;
        int selectedPort = (int)port.Value;
        try
        {
            if (serverMode)
            {
                TrackingServer? server = null;
                server = new TrackingServer(request => Service.ReplyToTrackingRequest(actor, request), message => Post(current, () =>
                {
                    AddHistory(message);
                    peers.Items.Clear();
                    peers.Items.AddRange(server!.Clients);
                }));
                SetState("Starting");
                await Task.Run(async () =>
                {
                    if (!Service.IsAdmin(actor)) throw new UnauthorizedAccessException("Administrator access is required.");
                    await server.ListenAsync(selectedPort, p => Post(current, () =>
                    {
                        SetState("Listening");
                        AddHistory($"Listening on 127.0.0.1:{p}");
                    }), current.Token);
                });
            }
            else
            {
                SetState("Connecting");
                using var socket = new TrackingClient();
                await socket.ConnectAsync(address, selectedPort, current.Token);
                current.Token.ThrowIfCancellationRequested();
                client = socket;
                connected = true;
                if (!IsDisposed)
                {
                    RefreshButtons();
                    SetState("Connected");
                    AddHistory($"Connected to {address}:{selectedPort}");
                }
                await socket.ReceiveAsync(reply => Post(current, () => AddHistory(reply)), current.Token);
            }
            if (!IsDisposed) SetState(serverMode ? "Stopped" : "Disconnected");
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested)
        { if (!IsDisposed) SetState(serverMode ? "Stopped" : "Disconnected"); }
        catch (Exception ex)
        {
            AppLog.Write(ex, "Tracking session");
            if (!IsDisposed) { SetState("Connection failed"); AddHistory(ex.Message); }
        }
        finally
        {
            current.Cancel();
            session = null;
            client = null;
            connected = false;
            if (!IsDisposed)
            {
                AddHistory(state.Text);
                peers.Items.Clear();
                RefreshButtons();
            }
        }
    }

    private async Task SendAsync()
    {
        if (client is not { } socket || session is not { } current || sending || Main.CurrentUser is not User actor) return;
        string number = order.Text;
        CancellationToken token = current.Token;
        sending = true;
        RefreshButtons();
        try
        {
            string request = await Task.Run(() => Service.CreateTrackingRequest(actor, number), token);
            token.ThrowIfCancellationRequested();
            await socket.SendAsync(request, token);
            if (!IsDisposed && session == current) AddHistory($"Requested {number.Trim()}");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { /* Session state is reported by RunSessionAsync. */ }
        catch (Exception ex)
        {
            AppLog.Write(ex, "Sending tracking request");
            if (session == current && !IsDisposed)
            {
                AddHistory(ex.Message);
                if (ex is IOException or System.Net.Sockets.SocketException) current.Cancel();
            }
        }
        finally { sending = false; if (!IsDisposed) RefreshButtons(); }
    }

    private void Post(CancellationTokenSource current, Action update)
    {
        if (IsDisposed || !IsHandleCreated) return;
        if (InvokeRequired)
        {
            try { BeginInvoke((Action)(() => Post(current, update))); }
            catch (InvalidOperationException) when (IsDisposed || !IsHandleCreated) { /* Page closed during dispatch. */ }
        }
        else if (session == current) update();
    }

    private void AddHistory(string message)
    {
        if (history.Items.Count == 300) history.Items.RemoveAt(0);
        history.Items.Add($"{DateTime.Now:T}  {message}");
        history.TopIndex = history.Items.Count - 1;
    }

    private void SetState(string value) => Localization.SetFormattedText(state, value);
    private void RefreshButtons()
    {
        start.Enabled = port.Enabled = session is null;
        host.Enabled = !serverMode && session is null;
        stop.Enabled = session is { IsCancellationRequested: false };
        send.Enabled = connected && stop.Enabled && !sending && !string.IsNullOrWhiteSpace(order.Text);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) session?.Cancel();
        base.Dispose(disposing);
    }
}
