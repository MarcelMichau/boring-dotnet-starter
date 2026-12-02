using System.Data;
using Microsoft.Data.SqlClient;
using OpenTelemetry;

namespace Starter.Messaging;

/// <summary>
/// The SQL application lock that makes one relay per module the active one (design-messaging.md): <c>sp_getapplock</c>
/// on <c>outbox-relay:&lt;module&gt;</c>, owned by the session of a connection held open for as long as the relay runs.
/// If the holder dies, SQL Server ends its session and releases the lock, and a waiting replica takes over.
/// </summary>
public sealed class OutboxLock : IAsyncDisposable
{
    private readonly SqlConnection _connection;
    private readonly string _resource;

    private OutboxLock(SqlConnection connection, string resource)
    {
        _connection = connection;
        _resource = resource;
    }

    public static string ResourceFor(string module) => $"outbox-relay:{module}";

    /// <summary>Waits up to <paramref name="wait"/> for the lock; null when another relay holds it.</summary>
    public static async Task<OutboxLock?> TryAcquireAsync(string connectionString, string module, TimeSpan wait, CancellationToken cancellationToken)
    {
        using var untraced = SuppressInstrumentationScope.Begin();   // replicas waiting for the lock retry every few seconds
        var settings = new SqlConnectionStringBuilder(connectionString) { Pooling = false, ConnectRetryCount = 0 };
        var connection = new SqlConnection(settings.ConnectionString);
        try
        {
            await connection.OpenAsync(cancellationToken);
            await using var command = new SqlCommand("sp_getapplock", connection) { CommandType = CommandType.StoredProcedure, CommandTimeout = (int)wait.TotalSeconds + 30 };
            command.Parameters.AddWithValue("@Resource", ResourceFor(module));
            command.Parameters.AddWithValue("@LockMode", "Exclusive");
            command.Parameters.AddWithValue("@LockOwner", "Session");
            command.Parameters.AddWithValue("@LockTimeout", (int)wait.TotalMilliseconds);
            var result = command.Parameters.Add("@Result", SqlDbType.Int);
            result.Direction = ParameterDirection.ReturnValue;
            await command.ExecuteNonQueryAsync(cancellationToken);

            // 0 = granted, 1 = granted after waiting; negative = timeout, cancelled, deadlock victim or error.
            if ((int)result.Value >= 0)
            {
                return new OutboxLock(connection, ResourceFor(module));
            }
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }

        await connection.DisposeAsync();
        return null;
    }

    /// <summary>
    /// False once the lock's connection has failed (e.g. a failover ended the session): the lock is gone and the relay
    /// must stop and compete for it again, or two relays could interleave sends.
    /// </summary>
    public async Task<bool> IsHeldAsync(CancellationToken cancellationToken)
    {
        using var untraced = SuppressInstrumentationScope.Begin();   // checked before every poll
        try
        {
            await using var command = new SqlCommand("SELECT APPLOCK_MODE('public', @Resource, 'Session')", _connection);
            command.Parameters.AddWithValue("@Resource", _resource);
            return (string?)await command.ExecuteScalarAsync(cancellationToken) == "Exclusive";
        }
        catch (SqlException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;   // the connection is broken or closed
        }
    }

    /// <summary>Closing the connection ends the session, which releases the lock.</summary>
    public ValueTask DisposeAsync() => _connection.DisposeAsync();
}
