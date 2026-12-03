using Microsoft.Data.SqlClient;

namespace Starter.Modularity.Persistence;

/// <summary>
/// Retention and erasure over every module's audit table (design-audit.md). Plain SQL over the conventional
/// <c>&lt;schema&gt;.AuditEntries</c> tables, so a new module is covered without registering anything. Each runs as its
/// job's identity: the <c>audit_retention</c> or <c>audit_erase</c> role, which sees only the audit tables.
/// </summary>
public static class AuditMaintenance
{
    /// <summary>The value an erased actor's ID is replaced with: the history of what changed stays, who is removed.</summary>
    public const string ErasedActor = "erased";

    /// <summary>Deletes entries older than <paramref name="cutoff"/>, in batches, per module. Returns the rows deleted per schema.</summary>
    public static async Task<IReadOnlyDictionary<string, long>> DeleteExpiredAsync(
        SqlConnection connection, DateTimeOffset cutoff, int batchSize, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);

        var deleted = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var schema in await ModuleTables.SchemasWithAsync(connection, "AuditEntries", cancellationToken))
        {
            long total = 0;
            while (true)
            {
                await using var command = new SqlCommand(
                    $"DELETE TOP (@batch) FROM {ModuleTables.Quote(schema)}.[AuditEntries] WHERE [OccurredAt] < @cutoff;", connection);
                command.Parameters.AddWithValue("@batch", batchSize);
                command.Parameters.AddWithValue("@cutoff", cutoff);
                var rows = await command.ExecuteNonQueryAsync(cancellationToken);
                total += rows;
                if (rows < batchSize)
                {
                    break;
                }
            }

            deleted[schema] = total;
        }

        return deleted;
    }

    /// <summary>
    /// Replaces <paramref name="actorId"/> with <see cref="ErasedActor"/> in <c>ActorId</c> and <c>OnBehalfOfId</c> of every
    /// module's audit table. Returns the rows changed per schema.
    /// </summary>
    public static async Task<IReadOnlyDictionary<string, long>> EraseActorAsync(SqlConnection connection, string actorId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId);
        if (string.Equals(actorId, ErasedActor, StringComparison.Ordinal))
        {
            throw new ArgumentException("That actor is already erased.", nameof(actorId));
        }

        var changed = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var schema in await ModuleTables.SchemasWithAsync(connection, "AuditEntries", cancellationToken))
        {
            var table = $"{ModuleTables.Quote(schema)}.[AuditEntries]";
            await using var command = new SqlCommand(
                $"""
                UPDATE {table} SET [ActorId] = @erased WHERE [ActorId] = @actor;
                DECLARE @actors INT = @@ROWCOUNT;
                UPDATE {table} SET [OnBehalfOfId] = @erased WHERE [OnBehalfOfId] = @actor;
                SELECT @actors + @@ROWCOUNT;
                """,
                connection);
            command.Parameters.AddWithValue("@actor", actorId);
            command.Parameters.AddWithValue("@erased", ErasedActor);
            changed[schema] = Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), System.Globalization.CultureInfo.InvariantCulture);
        }

        return changed;
    }
}

/// <summary>The conventional per-module tables (outbox, inbox, audit), found by name in every schema.</summary>
public static class ModuleTables
{
    /// <summary>The schemas that have a table called <paramref name="table"/> and that the caller may see.</summary>
    public static async Task<IReadOnlyList<string>> SchemasWithAsync(SqlConnection connection, string table, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        await using var command = new SqlCommand(
            "SELECT s.name FROM sys.tables t JOIN sys.schemas s ON s.schema_id = t.schema_id WHERE t.name = @table ORDER BY s.name;", connection);
        command.Parameters.AddWithValue("@table", table);
        var schemas = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            schemas.Add(reader.GetString(0));
        }

        return schemas;
    }

    public static string Quote(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return $"[{name.Replace("]", "]]", StringComparison.Ordinal)}]";
    }
}
