using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using MyForm.Data;
using TechHub.LocalMailProxy.Security;

namespace MyForm.Services;

public sealed class EmailNotifications
{
    private static readonly HttpClient Client = new(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(8) };
    private readonly AppService app;
    private readonly HttpClient client;
    private readonly Func<string?> tokenProvider;
    public string LastError { get; private set; } = "";
    public EmailNotifications(AppService service) : this(service, Client, DpapiStore.GetLocalToken) { }
    internal EmailNotifications(AppService service, HttpClient httpClient, Func<string?> localTokenProvider)
    {
        app = service;
        client = httpClient;
        tokenProvider = localTokenProvider;
    }

    public Task<bool> SendOrderAsync(Order order, CancellationToken token = default) => SendAsync(
        "OrderConfirmation", order.Email, $"TechHub order {order.Number} confirmed",
        $"<h1>Thank you for your order</h1><p>Your order <b>{Encode(order.Number)}</b> is saved.</p><p>Status: {Encode(order.Status)} · Total: {order.Total:N2} EGP</p>",
        "order:" + order.Number, token);

    public async Task<bool> SendOrderPlacedAsync(Order order, CancellationToken token = default)
    {
        bool customer = await SendAsync("OrderPlaced", order.Email, $"We received TechHub order {order.Number}",
            $"<h1>Order received</h1><p>Hello {Encode(order.Customer)}, we saved order <b>{Encode(order.Number)}</b>.</p><p>Total: {order.Total:N2} EGP</p>",
            "order-placed:" + order.Number, token).ConfigureAwait(false);
        var administrator = app.MailSettings().AdministratorEmail;
        if (!string.IsNullOrWhiteSpace(administrator))
            _ = await SendAsync("NewOrderAlert", administrator, $"New TechHub order {order.Number}",
                $"<p>Customer: {Encode(order.Customer)}</p><p>Order: {Encode(order.Number)} · {order.Total:N2} EGP</p>",
                "admin-order:" + order.Number, token).ConfigureAwait(false);
        return customer;
    }

    public async Task<bool> SendOrderConfirmationAsync(Order order, CancellationToken token = default)
    {
        bool customer = await SendAsync("OrderConfirmation", order.Email, $"TechHub order {order.Number} confirmed",
            $"<h1>Order confirmed</h1><p>Hello {Encode(order.Customer)}, order <b>{Encode(order.Number)}</b> is confirmed.</p><p>Total: {order.Total:N2} EGP</p>",
            "order-confirmed:" + order.Number, token).ConfigureAwait(false);
        return customer;
    }

    public Task<bool> SendOrderStatusAsync(Order order, CancellationToken token = default) => SendAsync(
        "OrderStatus", order.Email, $"TechHub order {order.Number}: {order.Status}",
        $"<p>Order <b>{Encode(order.Number)}</b> status: {Encode(order.Status)}.</p><p>Total: {order.Total:N2} EGP</p>",
        "order-status:" + order.Number + ":" + order.Status, token);

    public Task<bool> SendVerificationCodeAsync(string recipient, string name, string code, string idempotencyKey, CancellationToken token = default) => SendAsync(
        "EmailVerification", recipient, "Verify your TechHub email address",
        $"<h2>Verify your email</h2><p>Hello {Encode(name)},</p><p>Your one-time verification code is:</p><p style=\"font-size:24px;font-weight:bold\">{Encode(code)}</p><p>It expires in 30 minutes.</p>", idempotencyKey, token);

    public Task<bool> SendSupportNotificationAsync(CustomerMessage message, string administratorEmail, CancellationToken token = default) => SendAsync(
        "SupportMessage", administratorEmail, "New TechHub support message",
        $"<p>From: {Encode(message.SenderName)} ({Encode(message.SenderEmail)})</p><p>Subject: {Encode(message.Subject)}</p><p>{Encode(message.Body).Replace("\n", "<br>")}</p>",
        "support-message:" + message.Id, token);

    public Task<bool> SendReplyAsync(CustomerMessage message, string reply, CancellationToken token = default) => SendAsync(
        "SupportReply", message.SenderEmail, "Re: " + message.Subject,
        $"<h2>TechHub support replied</h2><p>{Encode(reply).Replace("\n", "<br>")}</p><hr><p>Regarding: {Encode(message.Subject)}</p>",
        "message-reply:" + message.Id, token);

    public Task<bool> SendResetCodeAsync(string recipient, string name, string code, string idempotencyKey, CancellationToken token = default) => SendAsync(
        "PasswordReset", recipient, "Your TechHub password reset code",
        $"<h2>Password reset request</h2><p>Hello {Encode(name)},</p><p>Your one-time reset code is:</p><p style=\"font-size:24px;font-weight:bold\">{Encode(code)}</p><p>It expires in 20 minutes. If you did not request this, you can ignore this message.</p>",
        idempotencyKey, token);

    public Task<bool> SendTestAsync(string? destination = null, CancellationToken token = default)
    {
        var setting = app.MailSettings();
        string recipient = string.IsNullOrWhiteSpace(destination) ? setting.AdministratorEmail : destination;
        if (string.IsNullOrWhiteSpace(recipient)) return Task.FromResult(false);
        return SendAsync("ConfigurationTest", recipient, "TechHub email configuration test", "<p>Your local TechHub mail service is configured.</p>", "test:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(recipient.Trim().ToLowerInvariant() + ":" + DateTime.UtcNow.ToString("yyyyMMddHHmm")))), token);
    }

    public async Task<string> ProxyStatusAsync(CancellationToken token = default)
    {
        var setting = app.MailSettings();
        if (!IsLocalEndpoint(setting.EmailServiceUrl)) return "The configured email endpoint is not the local TechHub service.";
        try
        {
            using var response = await client.GetAsync(new Uri(new Uri(setting.EmailServiceUrl), "/health"), token).ConfigureAwait(false);
            return response.IsSuccessStatusCode ? "Local mail service is running." : $"Local mail service responded with {(int)response.StatusCode}.";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return "Status check cancelled."; }
        catch (Exception ex) { Helpers.AppLog.Write(ex, "Checking mail service status"); return "Local mail service is not running."; }
    }

    public async Task<bool> CheckLocalProxyAsync(CancellationToken token = default)
    {
        var setting = app.MailSettings();
        if (!IsLocalEndpoint(setting.EmailServiceUrl)) return false;
        try { using var response = await client.GetAsync(new Uri(new Uri(setting.EmailServiceUrl), "/health"), token).ConfigureAwait(false); return response.IsSuccessStatusCode; }
        catch (Exception ex) { Helpers.AppLog.Write(ex, "Checking mail service availability"); return false; }
    }

    private async Task<bool> SendAsync(string type, string recipient, string subject, string html, string key, CancellationToken token)
    {
        var settings = app.MailSettings(); var localToken = tokenProvider();
        if (!IsLocalEndpoint(settings.EmailServiceUrl)) { LastError = "Set the local proxy URL to http://127.0.0.1:47831/email."; return false; }
        if (string.IsNullOrWhiteSpace(localToken)) { LastError = "Configure the local mail service and Brevo API key first."; return false; }
        if (string.IsNullOrWhiteSpace(settings.SenderEmail)) { LastError = "Add the verified Brevo sender email in Settings."; return false; }
        var payload = new ProxyMailRequest(settings.SenderName, settings.SenderEmail, recipient, subject, html, StripHtml(html));
        using var request = new HttpRequestMessage(HttpMethod.Post, settings.EmailServiceUrl) { Content = JsonContent.Create(payload) };
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", localToken);
        request.Headers.TryAddWithoutValidation("Idempotency-Key", key);
        try
        {
            using var response = await client.SendAsync(request, token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                LastError = response.StatusCode switch
                {
                    System.Net.HttpStatusCode.Unauthorized => "Local mail service authentication failed. Reconfigure the local service.",
                    System.Net.HttpStatusCode.BadGateway => "Brevo rejected the message or could not be reached.",
                    System.Net.HttpStatusCode.GatewayTimeout => "Brevo did not respond before the delivery timeout.",
                    _ => $"Local mail service returned HTTP {(int)response.StatusCode}."
                };
                RecordDelivery(type, key, recipient, "Failed");
                return false;
            }
            LastError = "";
            RecordDelivery(type, key, recipient, "Accepted");
            return true;
        }
        catch (HttpRequestException) { LastError = "The local mail service is not running."; RecordDelivery(type, key, recipient, "Failed"); return false; }
        catch (TaskCanceledException) { LastError = "Email delivery timed out."; RecordDelivery(type, key, recipient, "Failed"); return false; }
    }

    private static void RecordDelivery(string type, string key, string recipient, string status)
    {
        try
        {
            using var db = SqliteDatabase.OpenConnection();
            string recipientHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(recipient.Trim().ToLowerInvariant())));
            using var command = db.CreateCommand();
            command.CommandText = "INSERT INTO EmailDeliveries(\"Key\",Type,RecipientHash,Status,CreatedAt,SentAt) VALUES($key,$type,$recipient,$status,$created,$sent);";
            command.Parameters.AddWithValue("$key", key);
            command.Parameters.AddWithValue("$type", type);
            command.Parameters.AddWithValue("$recipient", recipientHash);
            command.Parameters.AddWithValue("$status", status);
            command.Parameters.AddWithValue("$created", DateTime.Now.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$sent", status == "Accepted" ? DateTime.Now.ToString("O", System.Globalization.CultureInfo.InvariantCulture) : (object)DBNull.Value);
            command.ExecuteNonQuery();
        }
        catch (Exception ex) { Helpers.AppLog.Write(ex, "Recording mail delivery"); }
    }

    private static bool IsLocalEndpoint(string endpoint)
    {
        return Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) && uri.Scheme == "http" &&
            uri.Host == "127.0.0.1" && uri.Port == 47831;
    }
    private static string Encode(string value) => System.Net.WebUtility.HtmlEncode(value);
    private static string StripHtml(string html) => System.Text.RegularExpressions.Regex.Replace(html, "<[^>]+>", " ").Trim();
    private sealed record ProxyMailRequest(string SenderName, string SenderEmail, string Recipient, string Subject, string HtmlContent, string TextContent);
}
