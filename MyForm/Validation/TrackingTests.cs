using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Threading.Channels;
using MyForm.Data;
using MyForm.Services;

namespace MyForm.Validation;

internal static class TrackingTests
{
    internal static async Task Run(AppService app, User admin, User customer, User outsider, Order order,
        string directory, Action<bool, string> check)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var logs = new ConcurrentQueue<string>();
        var server = new TrackingServer(request => app.ReplyToTrackingRequest(admin, request), logs.Enqueue);
        string expected = $"{order.Number} | {order.Status}";
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        var ready = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task listening = server.ListenAsync(0, p => ready.SetResult(p), stop.Token);
        int port = await ready.Task.WaitAsync(timeout.Token);
        using var first = new TrackingClient();
        using var second = new TrackingClient();
        try
        {
            bool busy = false;
            try { await server.ListenAsync(port, _ => { }, timeout.Token); }
            catch (SocketException) { busy = true; }
            check(busy, "A second listener reports the occupied TCP port");
            await Task.WhenAll(first.ConnectAsync("localhost", port, timeout.Token), second.ConnectAsync("127.0.0.1", port, timeout.Token));
            var firstReplies = Channel.CreateUnbounded<string>();
            var secondReplies = Channel.CreateUnbounded<string>();
            Task firstReader = first.ReceiveAsync(message => firstReplies.Writer.TryWrite(message), timeout.Token);
            Task secondReader = second.ReceiveAsync(message => secondReplies.Writer.TryWrite(message), timeout.Token);
            string request = app.CreateTrackingRequest(customer, order.Number);
            await Task.WhenAll(first.SendAsync(request, timeout.Token),
                second.SendAsync(app.CreateTrackingRequest(outsider, order.Number), timeout.Token));
            check(await firstReplies.Reader.ReadAsync(timeout.Token) == expected, "Signed-in customer receives the persisted status via TCP");
            check(await secondReplies.Reader.ReadAsync(timeout.Token) == "Order unavailable for this account.", "Independent simultaneous client cannot read another customer's order");
            check(server.Clients.Length == 2, "Connected-client list contains both real endpoints");
            await first.SendAsync(request, timeout.Token);
            check(await firstReplies.Reader.ReadAsync(timeout.Token) == "Order unavailable for this account.", "One-use tracking authorization cannot be reused");
            await first.SendAsync(app.CreateTrackingRequest(customer, order.Number), timeout.Token);
            check(await firstReplies.Reader.ReadAsync(timeout.Token) == expected, "Repeated messages are framed on the same TCP connection");
            first.Dispose();
            try { await firstReader; } catch (Exception ex) when (ex is IOException or ObjectDisposedException or SocketException) { /* locally closed reader */ }
            while (server.Clients.Length != 1) await Task.Delay(10, timeout.Token);
            await second.SendAsync(app.CreateTrackingRequest(customer, order.Number), timeout.Token);
            check(await secondReplies.Reader.ReadAsync(timeout.Token) == expected, "A remaining client still receives replies after the first disconnects");
            stop.Cancel();
            await listening;
            await secondReader.WaitAsync(timeout.Token);
            check(server.Clients.Length == 0, "Server shutdown releases clients and remote EOF terminates an idle client reader");
            check(logs.Any(s => s.Contains("requested")) && logs.Any(s => s.Contains("disconnected")), "Actual requests and disconnects appear in the server log");
        }
        finally { stop.Cancel(); await listening; }
        using (var reconnect = new TrackingClient())
        {
            bool refused = false;
            try { await reconnect.ConnectAsync("localhost", port, timeout.Token); }
            catch (SocketException) { refused = true; }
            check(refused, "Client reports a connection failure when server is stopped");
        }
        using var restart = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        var again = server.ListenAsync(port, _ => { }, restart.Token);
        try
        {
            using var peer = new TrackingClient();
            await peer.ConnectAsync("localhost", port, timeout.Token);
            var received = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var reader = peer.ReceiveAsync(message => received.TrySetResult(message), timeout.Token);
            await peer.SendAsync(app.CreateTrackingRequest(admin, order.Number), timeout.Token);
            check(await received.Task.WaitAsync(timeout.Token) == expected, "Restart on the same port and reconnect exchange a fresh status");
            restart.Cancel();
            await reader;
        }
        finally { restart.Cancel(); await again; }

        string path = Path.Combine(directory, "orders.csv");
        var updates = new List<ExportProgress>();
        using var cancelExport = new CancellationTokenSource();
        File.WriteAllText(path, "previous report");
        bool cancelled = false;
        try
        {
            await app.ExportOrdersAsync(admin, path, new Reporter(p => { if (p.Written > 0) cancelExport.Cancel(); }), cancelExport.Token);
        }
        catch (OperationCanceledException) { cancelled = true; }
        check(cancelled && File.ReadAllText(path) == "previous report" && !Directory.EnumerateFiles(directory, ".techhub-*.tmp").Any(),
            "Cancellation during CSV writing preserves the previous report and removes the partial file");
        int count = await app.ExportOrdersAsync(admin, path, new Reporter(updates.Add), timeout.Token);
        check(count == 1 && File.ReadAllLines(path).Length == 2 && File.ReadAllText(path).Contains(order.Number),
            "Restarted export publishes a CSV with the actual order");
        check(updates.SequenceEqual([new ExportProgress(0, 1), new ExportProgress(1, 1)]), "Progress counts exactly the rows written");
        bool denied = false;
        try { await app.ExportOrdersAsync(customer, path, new Reporter(updates.Add), timeout.Token); }
        catch (UnauthorizedAccessException) { denied = true; }
        check(denied, "CSV export enforces administrator access");
    }

    private sealed class Reporter(Action<ExportProgress> action) : IProgress<ExportProgress>
    {
        public void Report(ExportProgress value) => action(value);
    }
}
