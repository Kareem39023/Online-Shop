using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TechHub.LocalMailProxy.Security;

namespace TechHub.LocalMailProxy;

public sealed record MailRequest(string SenderName, string SenderEmail, string Recipient, string Subject, string HtmlContent, string? TextContent = null);
public sealed record MailResult(bool Success, string Message, string? MessageId = null);

internal static class MailValidation
{
    public static bool IsEmail(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        try { return new MailAddress(value).Address.Equals(value, StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    public static string Fingerprint(MailRequest request) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request)));
    public static string HashKey(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
    public static bool ValidKey(string? key) => !string.IsNullOrWhiteSpace(key) && key.Length <= 200 && key.Length >= 8 && key.All(c => !char.IsControl(c));

    public static string? Validate(MailRequest? request, MailProxySecrets secrets)
    {
        if (request is null) return "Email payload is incomplete.";
        if (!IsEmail(request.Recipient)) return "Recipient email is invalid.";
        if (!IsEmail(request.SenderEmail) || !request.SenderEmail.Equals(secrets.SenderEmail, StringComparison.OrdinalIgnoreCase)) return "Sender does not match the verified local configuration.";
        if (string.IsNullOrWhiteSpace(request.Subject) || request.Subject.Length > 180) return "Subject is required and must be under 180 characters.";
        if (string.IsNullOrWhiteSpace(request.HtmlContent) && string.IsNullOrWhiteSpace(request.TextContent)) return "Email content is empty.";
        if ((request.HtmlContent?.Length ?? 0) > 180_000 || (request.TextContent?.Length ?? 0) > 80_000) return "Email content is too large.";
        return null;
    }
}
