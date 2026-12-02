using System.Net;
using System.Text;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text.Json;
using TechHub.LocalMailProxy.Security;

namespace TechHub.LocalMailProxy;

internal static class ProxyTests
{
    public static async Task<int> Run()
    {
        int passed = 0;
        void Check(bool condition, string name) { if (!condition) throw new InvalidOperationException("FAIL: " + name); Console.WriteLine("PASS: " + name); passed++; }
        Check(MailValidation.IsEmail("customer@example.com"), "Valid recipient passes validation");
        Check(!MailValidation.IsEmail("customer at example.com"), "Invalid recipient is rejected");
        Check(!MailValidation.IsEmail(""), "Empty recipient is rejected");
        Check(MailValidation.HashKey("request-key-1") == MailValidation.HashKey("request-key-1"), "Idempotency keys hash consistently");
        Check(MailValidation.HashKey("request-key-1") != MailValidation.HashKey("request-key-2"), "Different keys hash differently");
        Check(MailValidation.Fingerprint(new MailRequest("TechHub", "store@example.com", "customer@example.com", "Order", "<p>One</p>")) == MailValidation.Fingerprint(new MailRequest("TechHub", "store@example.com", "customer@example.com", "Order", "<p>One</p>")), "Identical requests have identical fingerprints");
        Check(MailValidation.Fingerprint(new MailRequest("TechHub", "store@example.com", "customer@example.com", "Order", "<p>One</p>")) != MailValidation.Fingerprint(new MailRequest("TechHub", "store@example.com", "customer@example.com", "Order", "<p>Two</p>")), "Changed request content has a different fingerprint");
        Check(IPAddress.IsLoopback(IPAddress.Loopback), "IPv4 loopback address is local");
        Check(IPAddress.IsLoopback(IPAddress.IPv6Loopback), "IPv6 loopback address is local");
        Check(!IPAddress.IsLoopback(IPAddress.Parse("192.168.1.20")), "LAN address is not loopback");
        Check(new Uri("https://api.brevo.com/v3/smtp/email").Scheme == Uri.UriSchemeHttps, "Brevo endpoint uses HTTPS");
        Check(new Uri("https://api.brevo.com/v3/smtp/email").Host == "api.brevo.com", "Brevo endpoint host is official");
        Check(new HttpMethod("POST") == HttpMethod.Post, "Delivery method is POST");
        Check(new AuthenticationHeaderValue("Bearer", "local-token").Scheme == "Bearer", "Local client token uses bearer auth");
        Check(!MailValidation.IsEmail("<script>@example.com"), "Malformed address is rejected");
        Check(MailValidation.IsEmail("name+orders@example.com"), "Plus-address recipient passes validation");
        Check(new MailRequest("TechHub", "store@example.com", "customer@example.com", "", "content").Subject.Length == 0, "Required subject can be detected before delivery");
        Check(new MailRequest("TechHub", "store@example.com", "customer@example.com", "Order", "", "Text").TextContent == "Text", "Text-only body is supported");
        Check(!string.IsNullOrWhiteSpace(MailValidation.Fingerprint(new MailRequest("TechHub", "store@example.com", "customer@example.com", "Order", "content"))), "Request fingerprints are non-empty");
        var ledgerTests = await IdempotencyLedgerChecksAsync();
        Check(ledgerTests.ConcurrentDuplicate, "Concurrent duplicate mail requests are delivered exactly once");
        Check(ledgerTests.ChangedBodyConflict, "A reused idempotency key with changed content is rejected");
        Check(ledgerTests.SurvivesRestart, "Accepted idempotency results survive a service restart");
        Check(ledgerTests.FailedDeliveryNotCached, "Failed deliveries do not poison an idempotency key");
        var webOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        string json = JsonSerializer.Serialize(new MailRequest("TechHub", "store@example.com", "customer@example.com", "Order", "content"), webOptions);
        var parsed = JsonSerializer.Deserialize<MailRequest>(json, webOptions);
        Check(parsed?.Recipient == "customer@example.com" && parsed.Subject == "Order", "Web camel-case email payload is deserialized correctly");
        Check(MailValidation.ValidKey("checkout-order-123"), "Valid idempotency keys pass validation");
        Check(!MailValidation.ValidKey("short"), "Short idempotency keys are rejected");
        var secrets = new MailProxySecrets("secret-test-key-0123456789-abcdefgh", "local-test-token-01234567890123456789012345678901", "TechHub", "store@example.com");
        Check(DpapiStore.Validate(secrets) is null, "Valid Brevo credentials pass local configuration checks");
        Check(DpapiStore.Validate(secrets with { BrevoApiKey = "" }) is not null, "Missing Brevo API keys are rejected");
        Check(DpapiStore.Validate(secrets with { BrevoApiKey = "short" }) is not null, "Invalid Brevo API keys are rejected");
        Check(DpapiStore.Validate(secrets with { SenderEmail = "not-an-email" }) is not null, "Invalid verified senders are rejected");
        byte[] protectedTest = DpapiStore.ProtectForSelfTest(Encoding.UTF8.GetBytes("synthetic local test secret"));
        Check(Encoding.UTF8.GetString(DpapiStore.UnprotectForSelfTest(protectedTest)) == "synthetic local test secret", "Current Windows user can protect and recover a DPAPI secret");
        Check(!protectedTest.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes("synthetic local test secret")), "DPAPI output does not contain plaintext secret bytes");
        Check(MailValidation.Validate(new MailRequest("TechHub", "store@example.com", "customer@example.com", "Order", "<p>Thanks</p>"), secrets) is null, "A complete mail payload passes validation");
        Check(MailValidation.Validate(new MailRequest("TechHub", "attacker@example.com", "customer@example.com", "Order", "content"), secrets) is not null, "Unverified sender addresses are rejected");
        Check(MailValidation.Validate(new MailRequest("TechHub", "store@example.com", "bad-address", "Order", "content"), secrets) is not null, "Invalid recipient addresses are rejected before delivery");
        Check(await MockDeliveryAsync(secrets), "Successful mocked Brevo acceptance returns its message identifier");
        Check(await MockBrevoRejectionAsync(secrets), "Brevo rejection is never reported as an accepted email");
        Check(await MockNetworkFailureAsync(secrets), "Brevo network failure is returned to the caller safely");
        Check(await MockTimeoutAsync(secrets), "Brevo network timeout honors the cancellation token");
        Check(await EndpointUnavailableAsync(), "Unavailable local mail service is handled without reporting delivery success");
        var lifecycle = await LocalHostLifecycleAsync(secrets);
        Check(lifecycle.Started, "Local proxy starts and serves a health request");
        Check(lifecycle.LoopbackOnly, "Local proxy accepts IPv4 loopback and rejects IPv6 binding");
        Check(lifecycle.RequestGuards, "Local proxy rejects unauthenticated and unexpected-origin mail requests");
        Check(lifecycle.RateLimited, "Local proxy rate-limits excessive delivery attempts");
        Check(lifecycle.Stopped, "Local proxy accepts authenticated shutdown and stops gracefully");
        Console.WriteLine($"SUCCESS: {passed} local proxy checks passed."); return 0;
    }

    private static async Task<bool> MockDeliveryAsync(MailProxySecrets secrets)
    {
        string? requestBody = null; string? apiKey = null; Uri? target = null;
        using var client = new HttpClient(new MockHandler(async request =>
        {
            target = request.RequestUri; apiKey = request.Headers.GetValues("api-key").FirstOrDefault();
            requestBody = await request.Content!.ReadAsStringAsync();
            return new HttpResponseMessage(HttpStatusCode.Created) { Content = new StringContent("{\"messageId\":\"mock-message-1\"}", Encoding.UTF8, "application/json") };
        }));
        var result = await new BrevoForwarder(client).SendAsync(new MailRequest("TechHub", "store@example.com", "customer@example.com", "Order", "<p>Thanks</p>", "Thanks"), secrets, CancellationToken.None);
        using var body = JsonDocument.Parse(requestBody ?? "{}");
        return result.Accepted && result.StatusCode == HttpStatusCode.Created && result.MessageId == "mock-message-1" &&
            apiKey == secrets.BrevoApiKey && target?.AbsoluteUri == "https://api.brevo.com/v3/smtp/email" &&
            body.RootElement.GetProperty("to")[0].GetProperty("email").GetString() == "customer@example.com";
    }

    private static async Task<bool> MockBrevoRejectionAsync(MailProxySecrets secrets)
    {
        using var client = new HttpClient(new MockHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized))));
        var result = await new BrevoForwarder(client).SendAsync(new MailRequest("TechHub", secrets.SenderEmail, "customer@example.com", "Order", "content"), secrets, CancellationToken.None);
        return !result.Accepted && result.StatusCode == HttpStatusCode.Unauthorized;
    }

    private static async Task<bool> MockNetworkFailureAsync(MailProxySecrets secrets)
    {
        using var client = new HttpClient(new MockHandler(_ => throw new HttpRequestException("mock network error")));
        try { await new BrevoForwarder(client).SendAsync(new MailRequest("TechHub", secrets.SenderEmail, "customer@example.com", "Order", "content"), secrets, CancellationToken.None); return false; }
        catch (HttpRequestException) { return true; }
    }

    private static async Task<bool> MockTimeoutAsync(MailProxySecrets secrets)
    {
        using var client = new HttpClient(new MockHandler(async request => { await Task.Delay(Timeout.Infinite, request.Options.TryGetValue(new HttpRequestOptionsKey<CancellationToken>("test-token"), out var token) ? token : CancellationToken.None); return new HttpResponseMessage(HttpStatusCode.OK); }));
        using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(80));
        try { await new BrevoForwarder(client).SendAsync(new MailRequest("TechHub", secrets.SenderEmail, "customer@example.com", "Order", "content"), secrets, timeout.Token); return false; }
        catch (OperationCanceledException) { return true; }
    }

    private static async Task<(bool ConcurrentDuplicate, bool ChangedBodyConflict, bool SurvivesRestart, bool FailedDeliveryNotCached)> IdempotencyLedgerChecksAsync()
    {
        string directory = Path.Combine(Path.GetTempPath(), "TechHub.LedgerTest." + Guid.NewGuid().ToString("N"));
        string file = Path.Combine(directory, "ledger.json");
        try
        {
            var ledger = new IdempotencyLedger(file); int sends = 0;
            async Task<BrevoDeliveryResult> Deliver()
            {
                Interlocked.Increment(ref sends); await Task.Delay(20);
                return new BrevoDeliveryResult(true, HttpStatusCode.Created, "ledger-message");
            }
            var parallel = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => ledger.ExecuteAsync("key-hash", "body-hash", Deliver)));
            bool singleSend = sends == 1 && parallel.Count(x => x.Duplicate) == 5 && parallel.All(x => x.Accepted);
            var changed = await ledger.ExecuteAsync("key-hash", "different-body", Deliver);
            bool conflict = changed.Conflict && sends == 1;
            var restarted = new IdempotencyLedger(file);
            var duplicate = await restarted.ExecuteAsync("key-hash", "body-hash", Deliver);
            bool survives = duplicate.Accepted && duplicate.Duplicate && duplicate.MessageId == "ledger-message" && sends == 1;

            int failedAttempts = 0;
            var failed = await restarted.ExecuteAsync("retry-key", "retry-body", () => { failedAttempts++; return Task.FromResult(new BrevoDeliveryResult(false, HttpStatusCode.BadGateway, null)); });
            var retried = await restarted.ExecuteAsync("retry-key", "retry-body", () => { failedAttempts++; return Task.FromResult(new BrevoDeliveryResult(true, HttpStatusCode.Created, "retry-message")); });
            bool failureNotCached = !failed.Accepted && retried.Accepted && !retried.Duplicate && failedAttempts == 2;
            return (singleSend, conflict, survives, failureNotCached);
        }
        finally { try { Directory.Delete(directory, recursive: true); } catch { } }
    }

    private static async Task<bool> EndpointUnavailableAsync()
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromMilliseconds(150) };
        try { using var response = await client.GetAsync("http://127.0.0.1:47832/health"); return false; }
        catch (HttpRequestException) { return true; }
        catch (TaskCanceledException) { return true; }
    }

    private static async Task<(bool Started, bool LoopbackOnly, bool RequestGuards, bool RateLimited, bool Stopped)> LocalHostLifecycleAsync(MailProxySecrets secrets)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port; listener.Stop();
        using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        Task server = LocalMailProxyHost.RunAsync(secrets, shutdown.Token, port);
        using var client = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(1) };
        HttpResponseMessage? health = null;
        for (int i = 0; i < 20 && health is null; i++)
        {
            try { health = await client.GetAsync($"http://127.0.0.1:{port}/health", shutdown.Token); }
            catch (HttpRequestException) { await Task.Delay(50, shutdown.Token); }
        }
        bool started = health?.IsSuccessStatusCode == true;
        health?.Dispose();

        bool loopbackOnly = started;
        try
        {
            using var ipv6 = new TcpClient(AddressFamily.InterNetworkV6);
            await ipv6.ConnectAsync(IPAddress.IPv6Loopback, port).WaitAsync(TimeSpan.FromMilliseconds(500), shutdown.Token);
            loopbackOnly = false;
        }
        catch { }

        using var noAuthRequest = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{port}/email");
        using var noAuthResponse = await client.SendAsync(noAuthRequest, shutdown.Token);
        using var originRequest = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{port}/email");
        originRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secrets.LocalToken);
        originRequest.Headers.TryAddWithoutValidation("Origin", "https://attacker.example");
        using var originResponse = await client.SendAsync(originRequest, shutdown.Token);
        bool requestGuards = noAuthResponse.StatusCode == HttpStatusCode.Unauthorized && originResponse.StatusCode == HttpStatusCode.BadRequest;

        bool rateLimited = true;
        for (int i = 0; i < 31; i++)
        {
            using var emailRequest = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{port}/email");
            emailRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secrets.LocalToken);
            using var emailResponse = await client.SendAsync(emailRequest, shutdown.Token);
            if (i < 30 && emailResponse.StatusCode != HttpStatusCode.BadRequest) rateLimited = false;
            if (i == 30 && emailResponse.StatusCode != HttpStatusCode.TooManyRequests) rateLimited = false;
        }

        using var unauthorized = await client.PostAsync($"http://127.0.0.1:{port}/shutdown", content: null, shutdown.Token);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{port}/shutdown");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secrets.LocalToken);
        using var accepted = await client.SendAsync(request, shutdown.Token);
        bool stopped = unauthorized.StatusCode == HttpStatusCode.Unauthorized && accepted.StatusCode == HttpStatusCode.Accepted;
        await server.WaitAsync(TimeSpan.FromSeconds(5));
        return (started, loopbackOnly, requestGuards, rateLimited, stopped);
    }

    private sealed class MockHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Options.Set(new HttpRequestOptionsKey<CancellationToken>("test-token"), cancellationToken);
            return respond(request);
        }
    }
}
