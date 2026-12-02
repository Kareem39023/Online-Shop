using System.Security.Cryptography;
using System.Text;

namespace MyForm.Helpers;

public static class Passwords
{
    private const int Iterations = 210_000;

    public static string Hash(string password)
    {
        Validate(password);
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        return $"pbkdf2:{Iterations}:{Convert.ToBase64String(salt)}:{Convert.ToBase64String(hash)}";
    }

    public static bool Verify(string password, string stored, out bool upgrade)
    {
        upgrade = false;
        if (password is null || password.Length > 128 || string.IsNullOrWhiteSpace(stored)) return false;
        try
        {
            if (stored.StartsWith("pbkdf2:", StringComparison.OrdinalIgnoreCase))
            {
                var parts = stored.Split(':');
                if (parts.Length != 4 || !int.TryParse(parts[1], out int iterations) || iterations < 50_000 || iterations > 1_000_000) return false;
                byte[] salt = Convert.FromBase64String(parts[2]);
                byte[] expected = Convert.FromBase64String(parts[3]);
                if (salt.Length is < 8 or > 64 || expected.Length is < 16 or > 64) return false;
                byte[] actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
                upgrade = iterations < Iterations;
                return CryptographicOperations.FixedTimeEquals(actual, expected);
            }

            // Legacy imported accounts stored a SHA-256 hex digest; replace it after a successful login.
            byte[] legacy = SHA256.HashData(Encoding.UTF8.GetBytes(password));
            byte[] legacyStored = Convert.FromHexString(stored);
            bool valid = CryptographicOperations.FixedTimeEquals(legacy, legacyStored);
            upgrade = valid;
            return valid;
        }
        catch (FormatException) { return false; }
    }

    public static void Validate(string password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < 8 || password.Length > 128 || password.Any(char.IsControl) || !password.Any(char.IsLetter) || !password.Any(char.IsDigit))
            throw new FieldValidationException("Password", RegistrationValidationMessages.Password);
    }
}
