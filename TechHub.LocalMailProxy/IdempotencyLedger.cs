using System.Net;
using System.Text.Json;

namespace TechHub.LocalMailProxy;

internal sealed record IdempotencyDeliveryResult(bool Accepted, bool Duplicate, bool Conflict, string? MessageId, HttpStatusCode? UpstreamStatus);

internal sealed class IdempotencyLedger(string filePath)
{
    private readonly SemaphoreSlim gate = new(1, 1);

    public async Task<IdempotencyDeliveryResult> ExecuteAsync(string keyHash, string bodyHash, Func<Task<BrevoDeliveryResult>> deliver, CancellationToken token = default)
    {
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var entries = Read();
            var prior = entries.FirstOrDefault(x => x.KeyHash == keyHash);
            if (prior is not null)
                return prior.BodyHash == bodyHash
                    ? new IdempotencyDeliveryResult(true, true, false, prior.MessageId, HttpStatusCode.OK)
                    : new IdempotencyDeliveryResult(false, false, true, null, null);

            var upstream = await deliver().ConfigureAwait(false);
            if (!upstream.Accepted) return new IdempotencyDeliveryResult(false, false, false, null, upstream.StatusCode);
            entries.RemoveAll(x => x.CreatedAt < DateTime.UtcNow.AddDays(-30));
            entries.Add(new LedgerEntry(keyHash, bodyHash, upstream.MessageId, DateTime.UtcNow));
            Write(entries);
            return new IdempotencyDeliveryResult(true, false, false, upstream.MessageId, upstream.StatusCode);
        }
        finally { gate.Release(); }
    }

    private List<LedgerEntry> Read()
    {
        if (!File.Exists(filePath)) return [];
        try { return JsonSerializer.Deserialize<List<LedgerEntry>>(File.ReadAllBytes(filePath)) ?? []; }
        catch (JsonException ex) { throw new InvalidDataException("The local email idempotency ledger is invalid; delivery was stopped to avoid duplicates.", ex); }
    }

    private void Write(List<LedgerEntry> entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
        string temporary = filePath + ".tmp";
        File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(entries));
        if (File.Exists(filePath)) File.Replace(temporary, filePath, null); else File.Move(temporary, filePath);
    }

    private sealed record LedgerEntry(string KeyHash, string BodyHash, string? MessageId, DateTime CreatedAt);
}
