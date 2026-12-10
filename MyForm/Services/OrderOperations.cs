using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using MyForm.Data;

namespace MyForm.Services;

internal readonly record struct ExportProgress(int Written, int Total)
{
    public int Percent => Total == 0 ? 100 : (int)(100L * Written / Total);
}

public sealed partial class AppService
{
    internal static string TrackingNumber(string value)
    {
        value = value.Trim().ToUpperInvariant();
        if (value.Length is 0 or > 64 || value.Any(ch => !char.IsAsciiLetterOrDigit(ch) && ch != '-'))
            throw new InvalidOperationException("Enter a valid order number.");
        return value;
    }

    // One request permit lets two local app instances share the existing sign-in
    // without sending the customer's password or trusting a user ID from the wire.
    internal string CreateTrackingRequest(User actor, string number)
    {
        number = TrackingNumber(number);
        using var db = SqliteDatabase.OpenConnection();
        using var tx = db.BeginTransaction();
        var user = RequireActiveSession(db, tx, actor);
        var now = DateTime.UtcNow;
        var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        Execute(db, tx, "DELETE FROM SecurityTokens WHERE Purpose LIKE 'Track:%' AND ExpiresAt <= $now;", ("$now", DateValue(now)));
        Execute(db, tx, """
            INSERT INTO SecurityTokens(UserId,Purpose,TokenHash,CreatedAt,ExpiresAt)
            VALUES($user,$purpose,$hash,$now,$expires);
            """, ("$user", user.Id), ("$purpose", "Track:" + number), ("$hash", TrackingHash(secret)),
            ("$now", DateValue(now)), ("$expires", DateValue(now.AddMinutes(1))));
        tx.Commit();
        return secret + " " + number;
    }

    private static string TrackingHash(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    internal string ReplyToTrackingRequest(User host, string request)
    {
        var parts = request.Split(' ');
        if (parts.Length != 2 || parts[0].Length != 64 || !parts[0].All(char.IsAsciiHexDigit))
            return "Invalid tracking request.";
        string number = TrackingNumber(parts[1]);
        using var db = SqliteDatabase.OpenConnection();
        using var tx = db.BeginTransaction();
        RequireAdmin(db, tx, host);
        using var consume = Command(db, tx, """
            DELETE FROM SecurityTokens WHERE Purpose=$purpose AND TokenHash=$hash AND ExpiresAt>$now
            RETURNING UserId;
            """, ("$purpose", "Track:" + number), ("$hash", TrackingHash(parts[0])), ("$now", DateValue(DateTime.UtcNow)));
        object? owner = consume.ExecuteScalar();
        string? status = null;
        if (owner is long userId)
        {
            status = ScalarString(db, tx, """
                SELECT o.Status FROM Orders o JOIN Users u ON u.Id=$user JOIN Roles r ON r.Id=u.RoleId
                WHERE u.Active=1 AND o.Number=$number COLLATE NOCASE AND (o.UserId=u.Id OR lower(r.Name)='admin');
                """, ("$user", userId), ("$number", number));
        }
        tx.Commit();
        return status is null ? "Order unavailable for this account." : $"{number} | {status}";
    }

    internal Dictionary<string, int> GetOrderStatusCounts(User actor)
    {
        using var db = SqliteDatabase.OpenConnection();
        RequireAdmin(db, null, actor);
        return QueryList(db, null, "SELECT Status,COUNT(*) FROM Orders GROUP BY Status;",
            row => (Status: row.GetString(0), Count: row.GetInt32(1))).ToDictionary(x => x.Status, x => x.Count);
    }

    // rowDelayMs is zero in normal use. The report screen can set it to make cancellation easy to demonstrate.
    internal Task<int> ExportOrdersAsync(User actor, string destination, IProgress<ExportProgress> progress, CancellationToken token, int rowDelayMs = 0)
    {
        var completion = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        // SQLite's reader and the CSV writer are synchronous. One worker owns both.
        var worker = new Thread(() =>
        {
            try { completion.SetResult(WriteOrderReport(actor, destination, progress, token, rowDelayMs)); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { completion.SetCanceled(token); }
            catch (Exception ex) { completion.SetException(ex); }
        }) { IsBackground = true, Name = "TechHub order export" };
        worker.Start();
        return completion.Task;
    }

    private int WriteOrderReport(User actor, string destination, IProgress<ExportProgress> progress, CancellationToken token, int rowDelayMs)
    {
        if (!Path.GetExtension(destination).Equals(".csv", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Choose a CSV file.");
        token.ThrowIfCancellationRequested();
        using var db = SqliteDatabase.OpenConnection();
        using var tx = db.BeginTransaction(deferred: true);
        RequireAdmin(db, tx, actor);
        int total = ScalarInt(db, tx, "SELECT count(*) FROM Orders;");
        string partial = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(destination))!, $".techhub-{Guid.NewGuid():N}.tmp");
        int written = 0;
        try
        {
            using (var file = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(file, new UTF8Encoding(true)))
            using (var cmd = Command(db, tx, "SELECT Number,Created,Status,Total FROM Orders ORDER BY Id;"))
            using (var rows = cmd.ExecuteReader())
            {
                writer.WriteLine("Order,Created,Status,Total (EGP)");
                progress.Report(new(0, total));
                int lastPercent = 0;
                while (rows.Read())
                {
                    token.ThrowIfCancellationRequested();
                    writer.WriteLine(string.Join(",", Csv(rows.GetString(0)), Csv(rows.GetString(1)), Csv(rows.GetString(2)),
                        DecimalValue(rows, 3).ToString(CultureInfo.InvariantCulture)));
                    var update = new ExportProgress(++written, total);
                    if (update.Percent != lastPercent)
                    {
                        progress.Report(update);
                        lastPercent = update.Percent;
                    }
                    // Waits on the worker thread only, and wakes immediately on cancellation.
                    if (rowDelayMs > 0) token.WaitHandle.WaitOne(rowDelayMs);
                }
            }
            tx.Commit();
            token.ThrowIfCancellationRequested();
            File.Move(partial, destination, overwrite: true);
            return written;
        }
        finally { File.Delete(partial); }
    }

    private static string Csv(string value)
    {
        if (value.TrimStart().FirstOrDefault() is '=' or '+' or '-' or '@') value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
