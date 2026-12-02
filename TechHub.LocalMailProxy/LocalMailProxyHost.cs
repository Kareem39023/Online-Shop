using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.HttpOverrides;
using TechHub.LocalMailProxy.Security;

namespace TechHub.LocalMailProxy;

internal static class LocalMailProxyHost
{
    private const string BrevoEndpoint = "https://api.brevo.com/v3/smtp/email";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(15) };
    private static readonly BrevoForwarder Forwarder = new(Client, BrevoEndpoint);
    private static readonly ConcurrentDictionary<string, Queue<DateTime>> RequestWindows = new();
    private static readonly string LedgerPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TechHub", "mail-proxy-idempotency.json");
    private static readonly IdempotencyLedger Ledger = new(LedgerPath);

    public static async Task RunAsync(MailProxySecrets secrets, CancellationToken cancellationToken, int port = 47831)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders(); builder.Logging.AddConsole(); builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 262144);
        builder.WebHost.UseUrls($"http://127.0.0.1:{port}");
        var app = builder.Build();
        app.MapPost("/shutdown", (HttpContext context, IHostApplicationLifetime lifetime) =>
        {
            if (!IsLoopback(context) || !IsAllowedHost(context, port)) return Results.BadRequest(new { error = "Local requests only." });
            if (!Authorized(context, secrets.LocalToken)) return Results.Unauthorized();
            context.Response.OnCompleted(() => { lifetime.StopApplication(); return Task.CompletedTask; });
            return Results.Accepted();
        });
        app.MapGet("/health", (HttpContext context) => IsAllowedHost(context, port) && IsLoopback(context) ? Results.Ok(new { status = "ok" }) : Results.BadRequest(new { error = "Local requests only." }));
        app.MapPost("/email", async (HttpContext context) =>
        {
            return await SendAsync(context, secrets, cancellationToken, port);
        });
        await app.RunAsync(cancellationToken);
    }

    private static async Task<IResult> SendAsync(HttpContext context, MailProxySecrets secrets, CancellationToken stopToken, int port)
    {
        if (!IsLoopback(context) || !IsAllowedHost(context, port)) return Results.BadRequest(new { error = "Local requests only." });
        if (!Authorized(context, secrets.LocalToken)) return Results.Unauthorized();
        if (!OriginAllowed(context)) return Results.BadRequest(new { error = "Unexpected request origin." });
        if (!WithinRateLimit(MailValidation.HashKey(secrets.LocalToken))) return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        if (context.Request.ContentLength is > 262144) return Results.BadRequest(new { error = "Email request is too large." });
        var key = context.Request.Headers["Idempotency-Key"].FirstOrDefault();
        if (!MailValidation.ValidKey(key)) return Results.BadRequest(new { error = "A valid Idempotency-Key is required." });

        MailRequest? request;
        try { request = await JsonSerializer.DeserializeAsync<MailRequest>(context.Request.Body, JsonOptions, stopToken); }
        catch (JsonException) { return Results.BadRequest(new { error = "Email payload is not valid JSON." }); }
        if (request is null) return Results.BadRequest(new { error = "Email payload is incomplete." });
        var validationError = MailValidation.Validate(request, secrets);
        if (validationError is not null) return Results.BadRequest(new { error = validationError });

        string keyHash = MailValidation.HashKey(key!); string bodyHash = MailValidation.Fingerprint(request);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stopToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            var delivery = await Ledger.ExecuteAsync(keyHash, bodyHash, () => Forwarder.SendAsync(request, secrets, timeout.Token), timeout.Token);
            if (delivery.Conflict) return Results.Conflict(new { success = false, error = "Idempotency-Key was already used for different content." });
            if (!delivery.Accepted) return Results.Json(new { success = false, error = "Brevo did not accept the message." }, statusCode: StatusCodes.Status502BadGateway);
            return Results.Json(new { success = true, messageId = delivery.MessageId, duplicate = delivery.Duplicate }, statusCode: StatusCodes.Status200OK);
        }
        catch (OperationCanceledException) when (!stopToken.IsCancellationRequested)
        { return Results.Json(new { success = false, error = "Email delivery timed out." }, statusCode: StatusCodes.Status504GatewayTimeout); }
        catch (HttpRequestException)
        { return Results.Json(new { success = false, error = "Brevo could not be reached." }, statusCode: StatusCodes.Status502BadGateway); }
    }

    private static bool Authorized(HttpContext context, string token)
    {
        var header = context.Request.Headers.Authorization.FirstOrDefault();
        if (header is null || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return false;
        byte[] actual = System.Text.Encoding.UTF8.GetBytes(header[7..]); byte[] expected = System.Text.Encoding.UTF8.GetBytes(token);
        return actual.Length == expected.Length && CryptographicOperations.FixedTimeEquals(actual, expected);
    }
    private static bool OriginAllowed(HttpContext context)
    {
        string? origin = context.Request.Headers.Origin.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(origin)) return true;
        return Uri.TryCreate(origin, UriKind.Absolute, out var uri) && uri.Scheme == "http" && uri.Host == "127.0.0.1" && uri.Port == 47831;
    }
    private static bool WithinRateLimit(string key)
    {
        var requests = RequestWindows.GetOrAdd(key, _ => new Queue<DateTime>());
        lock (requests)
        {
            DateTime cutoff = DateTime.UtcNow.AddMinutes(-1);
            while (requests.Count > 0 && requests.Peek() < cutoff) requests.Dequeue();
            if (requests.Count >= 30) return false;
            requests.Enqueue(DateTime.UtcNow);
            return true;
        }
    }
    private static bool IsLoopback(HttpContext context) => context.Connection.RemoteIpAddress is { } ip && IPAddress.IsLoopback(ip);
    private static bool IsAllowedHost(HttpContext context, int port) => context.Request.Host.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase) && context.Request.Host.Port == port;

}
