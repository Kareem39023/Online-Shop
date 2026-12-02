using System.Net;
using System.Security.Cryptography;
using System.Threading;
using TechHub.LocalMailProxy.Security;

namespace TechHub.LocalMailProxy;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        string command = args.FirstOrDefault()?.ToLowerInvariant() ?? "start";
        if (command is "configure" or "setup") return Configure();
        if (command == "--self-test") return await ProxyTests.Run();
        var secrets = DpapiStore.Load();
        if (DpapiStore.Validate(secrets) is { } configurationError)
        {
            Console.Error.WriteLine(configurationError + " Run: TechHub.LocalMailProxy configure");
            return 2;
        }
        var configuredSecrets = secrets ?? throw new InvalidOperationException("Mail service configuration is missing.");
        using var singleInstance = new Mutex(initiallyOwned: true, name: @"Local\TechHub.LocalMailProxy", createdNew: out bool ownsMutex);
        if (!ownsMutex)
        {
            Console.Error.WriteLine("The TechHub local mail service is already running.");
            return 0;
        }
        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, eventArgs) => { eventArgs.Cancel = true; stop.Cancel(); };
        try { await LocalMailProxyHost.RunAsync(configuredSecrets, stop.Token); return 0; }
        catch (Exception ex) { Console.Error.WriteLine("The local mail service could not start: " + ex.GetType().Name); return 1; }
    }

    private static int Configure()
    {
        Console.Write("Verified Brevo sender email: "); string? email = Console.ReadLine()?.Trim();
        if (string.IsNullOrWhiteSpace(email) || !MailValidation.IsEmail(email)) { Console.Error.WriteLine("Enter a valid sender email."); return 2; }
        Console.Write("Sender display name: "); string senderName = Console.ReadLine()?.Trim() ?? "TechHub";
        Console.Write("Brevo API key (input hidden): "); string apiKey = ReadSecret();
        if (string.IsNullOrWhiteSpace(apiKey)) { Console.Error.WriteLine("The API key cannot be empty."); return 2; }
        string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        try { DpapiStore.Save(new MailProxySecrets(apiKey, token, string.IsNullOrWhiteSpace(senderName) ? "TechHub" : senderName, email)); }
        catch (InvalidOperationException ex) { Console.Error.WriteLine(ex.Message); return 2; }
        CryptographicOperations.ZeroMemory(System.Text.Encoding.UTF8.GetBytes(apiKey));
        Console.WriteLine("Configuration saved for the current Windows user. The API key and local token are encrypted with DPAPI.");
        return 0;
    }

    private static string ReadSecret()
    {
        var value = new System.Text.StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter) { Console.WriteLine(); break; }
            if (key.Key == ConsoleKey.Backspace) { if (value.Length > 0) value.Length--; continue; }
            if (!char.IsControl(key.KeyChar)) value.Append(key.KeyChar);
        }
        return value.ToString();
    }
}
