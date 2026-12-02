using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using MyForm.Data;
using MyForm.Helpers;
using MyForm.Services;

namespace MyForm;

internal static class DemoAccountBootstrap
{
    private const string AdminEmail = "demo.admin@techhub.example.com";
    private const string CustomerEmail = "demo.customer@techhub.example.com";

    public static int Run(string requestedPath)
    {
        string databasePath = Path.GetFullPath(requestedPath);
        string? directory = Path.GetDirectoryName(databasePath);
        if (directory is null || !Path.GetFileName(directory).Equals("TechHub-Demo", StringComparison.OrdinalIgnoreCase) ||
            !Path.GetFileName(databasePath).Equals("techhub.db", StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine("Demo accounts can only be created in a new TechHub-Demo/techhub.db file.");
            return 2;
        }

        Directory.CreateDirectory(directory);
        if (File.Exists(databasePath))
        {
            Console.Error.WriteLine("The demo database already exists. It was left unchanged.");
            return 3;
        }

        string lockPath = databasePath + ".seed-lock";
        using FileStream? seedLock = TryAcquireLock(lockPath);
        if (seedLock is null || File.Exists(databasePath))
        {
            Console.Error.WriteLine("The demo database is already being created or already exists. It was left unchanged.");
            return 3;
        }

        string adminPassword = GeneratePassword();
        string customerPassword = GeneratePassword();
        Environment.SetEnvironmentVariable("TECHHUB_DATABASE_PATH", databasePath);
        try
        {
            SqliteDatabase.Initialize();
            var service = new AppService();
            var admin = service.CreateInitialAdmin("TechHub Demo Admin", AdminEmail, "01000000002", adminPassword);
            var customer = service.Register("TechHub Demo Customer", CustomerEmail, "01000000003", customerPassword, "Demo address, Cairo");

            var verification = new AppService();
            var adminLogin = verification.Login(AdminEmail, adminPassword);
            var customerLogin = verification.Login(CustomerEmail, customerPassword);
            if (adminLogin is null || customerLogin is null || !verification.IsAdmin(adminLogin) || verification.IsAdmin(customerLogin) ||
                !admin.Active || !customer.Active)
                throw new InvalidOperationException("Demo account authentication or authorization verification failed.");

            using var db = SqliteDatabase.OpenConnection();
            using var verificationQuery = db.CreateCommand();
            verificationQuery.CommandText = "SELECT COUNT(*),SUM(CASE WHEN length(PasswordHash)>0 THEN 0 ELSE 1 END) FROM Users;";
            using var verificationReader = verificationQuery.ExecuteReader();
            if (!verificationReader.Read() || verificationReader.GetInt64(0) != 2 || verificationReader.GetInt64(1) != 0)
                throw new InvalidOperationException("Demo account persistence verification failed.");

            Console.WriteLine("Created and verified a separate TechHub demo database.");
            Console.WriteLine("Admin email: " + AdminEmail);
            Console.WriteLine("Admin password: " + adminPassword);
            Console.WriteLine("Customer email: " + CustomerEmail);
            Console.WriteLine("Customer password: " + customerPassword);
            Console.WriteLine("Database: " + databasePath);
            Console.WriteLine("Passwords are random for this database and are not stored in source files or logs.");
            return 0;
        }
        catch (Exception ex)
        {
            AppLog.Write(ex, "Creating isolated demo database");
            foreach (string path in new[] { databasePath, databasePath + "-wal", databasePath + "-shm" })
                try { if (File.Exists(path)) File.Delete(path); } catch { }
            Console.Error.WriteLine("Demo database creation failed. No credentials were issued.");
            return 1;
        }
        finally
        {
            Environment.SetEnvironmentVariable("TECHHUB_DATABASE_PATH", null);
            seedLock?.Dispose();
            try { if (File.Exists(lockPath)) File.Delete(lockPath); } catch { }
        }
    }

    public static int Verify(string requestedPath, string adminPassword, string customerPassword)
    {
        string databasePath = Path.GetFullPath(requestedPath);
        if (!File.Exists(databasePath)) { Console.WriteLine("database_exists=false"); return 1; }
        string? previous = Environment.GetEnvironmentVariable("TECHHUB_DATABASE_PATH");
        try
        {
            Environment.SetEnvironmentVariable("TECHHUB_DATABASE_PATH", databasePath);
            var service = new AppService();
            var admin = service.Login(AdminEmail, adminPassword);
            var customer = service.Login(CustomerEmail, customerPassword);
            bool adminOk = admin is not null && service.IsAdmin(admin);
            bool customerOk = customer is not null && !service.IsAdmin(customer);
            Console.WriteLine($"database_exists=true admin_login={admin is not null} admin_role={adminOk} customer_login={customer is not null} customer_role={customerOk}");
            return adminOk && customerOk ? 0 : 1;
        }
        finally { Environment.SetEnvironmentVariable("TECHHUB_DATABASE_PATH", previous); }
    }

    private static FileStream? TryAcquireLock(string path)
    {
        try { return new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { return null; }
    }

    private static string GeneratePassword()
    {
        const string letters = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz";
        const string digits = "23456789";
        const string all = letters + digits + "-_.!";
        char[] password = new char[24];
        password[0] = letters[RandomNumberGenerator.GetInt32(letters.Length)];
        password[1] = digits[RandomNumberGenerator.GetInt32(digits.Length)];
        for (int i = 2; i < password.Length; i++) password[i] = all[RandomNumberGenerator.GetInt32(all.Length)];
        for (int i = password.Length - 1; i > 0; i--)
        {
            int j = RandomNumberGenerator.GetInt32(i + 1);
            (password[i], password[j]) = (password[j], password[i]);
        }
        return new string(password);
    }
}
