using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TechHub.LocalMailProxy.Security;

public sealed record MailProxySecrets(string BrevoApiKey, string LocalToken, string SenderName, string SenderEmail);

public static class DpapiStore
{
    private const int UiForbidden = 0x1;
    private static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TechHub", "mail-proxy.secrets");

    public static string? Validate(MailProxySecrets? secrets)
    {
        if (secrets is null) return "Mail service secrets are missing.";
        if (string.IsNullOrWhiteSpace(secrets.BrevoApiKey) || secrets.BrevoApiKey.Trim().Length < 24 || secrets.BrevoApiKey.Any(char.IsWhiteSpace)) return "The Brevo API key is missing or invalid.";
        if (string.IsNullOrWhiteSpace(secrets.LocalToken) || secrets.LocalToken.Length < 32) return "The local authorization token is invalid.";
        if (string.IsNullOrWhiteSpace(secrets.SenderName) || !MailSenderAddressIsValid(secrets.SenderEmail)) return "Configure a valid verified Brevo sender.";
        return null;
    }

    private static bool MailSenderAddressIsValid(string value)
    {
        try { return new System.Net.Mail.MailAddress(value).Address.Equals(value, StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    public static void Save(MailProxySecrets secrets)
    {
        if (Validate(secrets) is { } error) throw new InvalidOperationException(error);
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        byte[] plain = JsonSerializer.SerializeToUtf8Bytes(secrets);
        byte[] encrypted = Protect(plain);
        string temporary = FilePath + ".tmp";
        File.WriteAllBytes(temporary, encrypted);
        if (File.Exists(FilePath)) File.Replace(temporary, FilePath, null); else File.Move(temporary, FilePath);
        CryptographicOperations.ZeroMemory(plain);
    }

    public static MailProxySecrets? Load()
    {
        if (!File.Exists(FilePath)) return null;
        byte[] encrypted = File.ReadAllBytes(FilePath);
        byte[] plain = Unprotect(encrypted);
        try { return JsonSerializer.Deserialize<MailProxySecrets>(plain); }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    public static string? GetLocalToken() => Load()?.LocalToken;

    private static byte[] Protect(byte[] bytes) => Transform(bytes, protect: true);
    private static byte[] Unprotect(byte[] bytes) => Transform(bytes, protect: false);
    public static byte[] ProtectForSelfTest(byte[] bytes) => Transform(bytes, protect: true);
    public static byte[] UnprotectForSelfTest(byte[] bytes) => Transform(bytes, protect: false);

    private static byte[] Transform(byte[] bytes, bool protect)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("TechHub mail secrets are protected with Windows DPAPI.");
        IntPtr inputBuffer = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, inputBuffer, bytes.Length);
            var input = new DataBlob { Size = bytes.Length, Data = inputBuffer };
            bool ok = protect
                ? CryptProtectData(ref input, "TechHub local mail configuration", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, out var output)
                : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, out output);
            if (!ok) throw new CryptographicException(Marshal.GetLastWin32Error());
            try { byte[] result = new byte[output.Size]; Marshal.Copy(output.Data, result, 0, output.Size); return result; }
            finally { LocalFree(output.Data); }
        }
        finally { Marshal.FreeHGlobal(inputBuffer); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob { public int Size; public IntPtr Data; }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref DataBlob input, string description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob output);
    [DllImport("crypt32.dll", SetLastError = true)]
    private static extern bool CryptUnprotectData(ref DataBlob input, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob output);
    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr memory);
}
