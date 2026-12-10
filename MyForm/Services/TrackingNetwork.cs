using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using MyForm.Helpers;

namespace MyForm.Services;

internal static class TrackingWire
{
    internal const int DefaultPort = 47832;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private const int MaxBytes = 4096;

    internal static async Task<string?> ReadAsync(NetworkStream stream, CancellationToken token)
    {
        var header = new byte[4];
        if (await stream.ReadAsync(header.AsMemory(0, 1), token).ConfigureAwait(false) == 0) return null;
        await stream.ReadExactlyAsync(header.AsMemory(1), token).ConfigureAwait(false);
        int length = BinaryPrimitives.ReadInt32BigEndian(header);
        if (length is <= 0 or > MaxBytes) throw new InvalidDataException("Invalid tracking frame length.");
        var body = new byte[length];
        await stream.ReadExactlyAsync(body, token).ConfigureAwait(false);
        return Utf8.GetString(body);
    }

    internal static async Task WriteAsync(NetworkStream stream, string message, CancellationToken token)
    {
        var body = Utf8.GetBytes(message);
        if (body.Length is 0 or > MaxBytes) throw new InvalidDataException("Invalid tracking message size.");
        var frame = new byte[4 + body.Length];
        BinaryPrimitives.WriteInt32BigEndian(frame, body.Length);
        body.CopyTo(frame, 4);
        await stream.WriteAsync(frame, token).ConfigureAwait(false);
    }

    internal static IPAddress LocalAddress(string host)
    {
        host = host.Trim();
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return IPAddress.Loopback;
        if (IPAddress.TryParse(host, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork && IPAddress.IsLoopback(ip)) return ip;
        throw new InvalidOperationException("Enter localhost or an IPv4 loopback address.");
    }
}

internal sealed class TrackingServer(Func<string, string> reply, Action<string> log)
{
    private readonly object gate = new();
    private readonly Dictionary<string, Task> clients = new();
    internal string[] Clients { get { lock (gate) return clients.Keys.Order().ToArray(); } }

    internal async Task ListenAsync(int port, Action<int> started, CancellationToken token)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Server.ExclusiveAddressUse = true;
        listener.Start();
        try
        {
            started(((IPEndPoint)listener.LocalEndpoint).Port);
            while (true)
            {
                TcpClient peer = await listener.AcceptTcpClientAsync(lifetime.Token).ConfigureAwait(false);
                string endpoint = peer.Client.RemoteEndPoint!.ToString()!;
                lock (gate)
                {
                    clients.Add(endpoint, Task.Run(() => ServeAsync(peer, endpoint, lifetime.Token)));
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { log("Listener stopped."); }
        finally
        {
            listener.Stop();
            lifetime.Cancel();
            Task[] pending;
            lock (gate) pending = clients.Values.ToArray();
            await Task.WhenAll(pending).ConfigureAwait(false);
        }
    }

    private async Task ServeAsync(TcpClient peer, string endpoint, CancellationToken token)
    {
        try
        {
            log($"{endpoint} connected.");
            using (peer)
            {
                NetworkStream stream = peer.GetStream();
                // This loop is the only writer for this connection.
                while (await TrackingWire.ReadAsync(stream, token).ConfigureAwait(false) is { } request)
                {
                    string response;
                    try { response = reply(request); }
                    catch (InvalidOperationException ex) { response = ex.Message; }
                    catch (UnauthorizedAccessException) { response = "Tracking server authorization expired."; }
                    log($"{endpoint} requested an order status.");
                    await TrackingWire.WriteAsync(stream, response, token).ConfigureAwait(false);
                    log($"Reply sent to {endpoint}.");
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { log($"{endpoint} stopping."); }
        catch (Exception ex)
        {
            AppLog.Write(ex, "Order tracking connection");
            log($"{endpoint} connection error: {ex.GetType().Name}.");
        }
        finally
        {
            lock (gate) clients.Remove(endpoint);
            log($"{endpoint} disconnected.");
        }
    }
}

internal sealed class TrackingClient : IDisposable
{
    private readonly TcpClient socket = new(AddressFamily.InterNetwork);

    internal async Task ConnectAsync(string host, int port, CancellationToken token)
    {
        if (port is < 1 or > 65535) throw new InvalidOperationException("Enter a port from 1 to 65535.");
        await socket.ConnectAsync(TrackingWire.LocalAddress(host), port, token).ConfigureAwait(false);
    }

    internal Task SendAsync(string request, CancellationToken token) =>
        TrackingWire.WriteAsync(socket.GetStream(), request, token);

    internal async Task ReceiveAsync(Action<string> received, CancellationToken token)
    {
        var stream = socket.GetStream();
        while (await TrackingWire.ReadAsync(stream, token).ConfigureAwait(false) is { } reply)
            received(reply);
    }

    public void Dispose() => socket.Dispose();
}
