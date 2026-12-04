using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Starter.Modularity.Idempotency;

namespace Starter.Platform.Idempotency;

/// <summary>
/// Idempotency records in the <c>platform</c> schema (design-api-pipeline.md): kept 24 hours, and an in-progress
/// request owns its key for a 60-second lease, after which a retry may take it over.
/// </summary>
internal sealed class SqlIdempotencyStore(PlatformDbContext db, TimeProvider clock) : IIdempotencyStore
{
    private static readonly TimeSpan s_lease = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan s_retention = TimeSpan.FromHours(24);

    private IdempotencyRecord? _claimed;

    public async Task<IdempotencyClaim> BeginAsync(string callerId, string key, string requestHash, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var existing = await db.IdempotencyRecords.FindAsync([callerId, key], cancellationToken);
        if (existing is null)
        {
            var record = new IdempotencyRecord
            {
                CallerId = callerId,
                Key = key,
                RequestHash = requestHash,
                State = IdempotencyState.InProgress,
                LeaseUntil = now + s_lease,
                ExpiresAt = now + s_retention,
            };
            db.IdempotencyRecords.Add(record);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                return Claimed(record);
            }
            catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2627 or 2601 })
            {
                db.Entry(record).State = EntityState.Detached; // a concurrent request claimed it first
                return Held((await db.IdempotencyRecords.FindAsync([callerId, key], cancellationToken))!);
            }
        }

        var expired = existing.ExpiresAt <= now;
        // A lapsed lease means the earlier attempt died, or outlived the lease (accepted gap, see the design).
        var leaseLapsed = existing.State == IdempotencyState.InProgress && existing.LeaseUntil <= now && existing.RequestHash == requestHash;
        if (!expired && !leaseLapsed)
        {
            return Held(existing);
        }

        // An expired record is a new request.
        existing.RequestHash = requestHash;
        existing.State = IdempotencyState.InProgress;
        existing.LeaseUntil = now + s_lease;
        existing.ExpiresAt = expired ? now + s_retention : existing.ExpiresAt;
        existing.ResponseStatus = null;
        existing.ResponseHeaders = null;
        existing.ResponseBody = null;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return Claimed(existing);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another retry took the key over first; report its in-progress record.
            await db.Entry(existing).ReloadAsync(cancellationToken);
            return Held(existing);
        }
    }

    public async Task CompleteAsync(IdempotentResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        var record = _claimed ?? throw new InvalidOperationException("No idempotency key was claimed for this request.");
        record.State = IdempotencyState.Completed;
        record.ResponseStatus = response.Status;
        record.ResponseBody = response.Body;
        record.ResponseHeaders = JsonSerializer.Serialize(response.Headers, IdempotencyJsonContext.Default.IReadOnlyDictionaryStringString);
        await SaveIfStillOursAsync();
    }

    public async Task AbandonAsync()
    {
        var record = _claimed ?? throw new InvalidOperationException("No idempotency key was claimed for this request.");
        db.IdempotencyRecords.Remove(record);
        await SaveIfStillOursAsync();
    }

    private IdempotencyClaim Claimed(IdempotencyRecord record)
    {
        _claimed = record;
        return new IdempotencyClaim(Claimed: true, record.RequestHash, Response: null);
    }

    private static IdempotencyClaim Held(IdempotencyRecord record) =>
        new(Claimed: false, record.RequestHash, record.State == IdempotencyState.Completed
            ? new IdempotentResponse(
                record.ResponseStatus!.Value,
                JsonSerializer.Deserialize(record.ResponseHeaders ?? "{}", IdempotencyJsonContext.Default.IReadOnlyDictionaryStringString) ?? new Dictionary<string, string>(),
                record.ResponseBody ?? [])
            : null);

    /// <summary>
    /// Saves unless another request took the key over after our lease lapsed; that request owns the record now, and
    /// this response still goes to its client.
    /// </summary>
    private async Task SaveIfStillOursAsync()
    {
        try
        {
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (DbUpdateConcurrencyException)
        {
        }
    }
}

/// <summary>
/// Source-generated JSON for the replayed response headers (<see cref="IdempotencyRecord.ResponseHeaders"/>). Default
/// serializer options, the same as the rows already stored.
/// </summary>
[JsonSerializable(typeof(IReadOnlyDictionary<string, string>))]
internal sealed partial class IdempotencyJsonContext : JsonSerializerContext;
