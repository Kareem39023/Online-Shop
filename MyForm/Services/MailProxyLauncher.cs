using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using TechHub.LocalMailProxy.Security;

namespace MyForm.Services;

public static class MailProxyLauncher
{
    public static async Task StartIfConfiguredAsync()
    {
        try
        {
            if (DpapiStore.Load() is null) return;
            using var client = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromMilliseconds(800) };
            try
            {
                using var health = await client.GetAsync("http://127.0.0.1:47831/health").ConfigureAwait(false);
                if (health.IsSuccessStatusCode) return;
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
            { Helpers.AppLog.Write(ex, "Probing mail service before startup"); }
            string? local = FindExecutable();
            if (local is null) return;
            Process.Start(new ProcessStartInfo
            {
                FileName = local, Arguments = "start", WorkingDirectory = Path.GetDirectoryName(local)!,
                UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden
            });
        }
        catch (Exception ex) { Helpers.AppLog.Write(ex, "Starting configured mail service"); }
    }

    public static string? FindExecutable()
    {
        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        string[] candidates =
        [
            Path.Combine(AppContext.BaseDirectory, "LocalMailProxy", "TechHub.LocalMailProxy.exe"),
            Path.Combine(root, "TechHub.LocalMailProxy", "bin", "Release", "net8.0-windows", "TechHub.LocalMailProxy.exe"),
            Path.Combine(root, "TechHub.LocalMailProxy", "bin", "Debug", "net8.0-windows", "TechHub.LocalMailProxy.exe")
        ];
        return candidates.FirstOrDefault(File.Exists);
    }

    public static bool IsConfigured() => DpapiStore.Load() is not null;

    public static void Configure()
    {
        string? executable = FindExecutable();
        if (executable is null) throw new InvalidOperationException("Build TechHub.LocalMailProxy first.");
        Process.Start(new ProcessStartInfo { FileName = executable, Arguments = "configure", WorkingDirectory = Path.GetDirectoryName(executable)!, UseShellExecute = true });
    }

    public static void Start()
    {
        if (!IsConfigured()) throw new InvalidOperationException("Configure the Brevo sender and API key first.");
        string? executable = FindExecutable();
        if (executable is null) throw new InvalidOperationException("Build TechHub.LocalMailProxy first.");
        Process.Start(new ProcessStartInfo { FileName = executable, Arguments = "start", WorkingDirectory = Path.GetDirectoryName(executable)!, UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden });
    }

    public static async Task StopAsync(CancellationToken token = default)
    {
        string? secret = DpapiStore.GetLocalToken();
        if (string.IsNullOrWhiteSpace(secret)) throw new InvalidOperationException("The local mail service is not configured.");
        using var client = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(3) };
        using var request = new HttpRequestMessage(HttpMethod.Post, "http://127.0.0.1:47831/shutdown");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret);
        using var response = await client.SendAsync(request, token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"The service could not stop cleanly ({(int)response.StatusCode}).");
    }
}
