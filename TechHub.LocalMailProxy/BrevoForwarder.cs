using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using TechHub.LocalMailProxy.Security;

namespace TechHub.LocalMailProxy;

internal sealed record BrevoDeliveryResult(bool Accepted, HttpStatusCode StatusCode, string? MessageId);

internal sealed class BrevoForwarder(HttpClient client, string endpoint = "https://api.brevo.com/v3/smtp/email")
{
    public async Task<BrevoDeliveryResult> SendAsync(MailRequest request, MailProxySecrets secrets, CancellationToken token)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, endpoint);
        message.Headers.TryAddWithoutValidation("api-key", secrets.BrevoApiKey);
        message.Content = JsonContent.Create(new
        {
            sender = new { name = secrets.SenderName, email = secrets.SenderEmail },
            to = new[] { new { email = request.Recipient } }, subject = request.Subject,
            htmlContent = request.HtmlContent, textContent = request.TextContent
        });
        using var response = await client.SendAsync(message, token).ConfigureAwait(false);
        string? messageId = null;
        if (response.IsSuccessStatusCode)
        {
            try
            {
                await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
                using var json = await JsonDocument.ParseAsync(stream, cancellationToken: token).ConfigureAwait(false);
                if (json.RootElement.TryGetProperty("messageId", out var id)) messageId = id.GetString();
            }
            catch { }
        }
        return new BrevoDeliveryResult(response.IsSuccessStatusCode, response.StatusCode, messageId);
    }
}
