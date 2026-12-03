using Microsoft.Data.SqlClient;

namespace Starter.Messaging;

/// <summary>
/// Deletes relayed outbox rows once they can't matter any more (design-messaging.md, "Cleanup"): sent more than
/// <see cref="Retention"/> ago, far beyond the topics' 10-minute duplicate detection window. Every module's
/// <c>OutboxMessages</c> table, found by name. Unsent rows are never touched.
/// </summary>
public static class OutboxCleanup
{
    public static readonly TimeSpan Retention = TimeSpan.FromDays(7);

    public static async Task<IReadOnlyDictionary<string, long>> DeleteSentAsync(
        SqlConnection connection, DateTimeOffset now, int batchSize, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);

        var deleted = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var schema in await OutboxSchemasAsync(connection, cancellationToken))
        {
            long total = 0;
            while (true)
            {
                await using var command = new SqlCommand(
                    $"DELETE TOP (@batch) FROM [{schema.Replace("]", "]]", StringComparison.Ordinal)}].[OutboxMessages] WHERE [SentAt] IS NOT NULL AND [SentAt] < @cutoff;", connection);
                command.Parameters.AddWithValue("@batch", batchSize);
                command.Parameters.AddWithValue("@cutoff", now - Retention);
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

    /// <summary>Every module schema with an outbox table the caller may see.</summary>
    private static async Task<List<string>> OutboxSchemasAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(
            "SELECT s.name FROM sys.tables t JOIN sys.schemas s ON s.schema_id = t.schema_id WHERE t.name = N'OutboxMessages' ORDER BY s.name;", connection);
        var schemas = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            schemas.Add(reader.GetString(0));
        }

        return schemas;
    }
}
