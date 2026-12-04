using System.Net.Http.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Starter.Messaging;
using Starter.Modularity.Idempotency;
using Starter.Modularity.Jobs;
using Starter.Modularity.Persistence;
using Starter.Orders.Contracts;
using Starter.Orders.Domain;
using Starter.SharedKernel;
using Starter.Testing;
using Starter.Platform.Idempotency;
using Starter.Platform.Persistence;

namespace Starter.Orders.IntegrationTests;

/// <summary>
/// The jobs' database work as their own roles (design-audit.md, design-testing.md layer 6): retention deletes only
/// expired audit entries, erasure only pseudonymises actor columns, housekeeping deletes only what has expired, and
/// each role can do nothing else. Runs against every module schema found by name, here <c>orders</c>.
/// </summary>
[TestClass]
public sealed class JobDatabaseTests
{
    /// <summary>Permission denied on an object (229) or on a column (230).</summary>
    private static readonly int[] s_permissionDenied = [229, 230];

    /// <summary>Real time: the jobs and SQL Server's clock are both real here.</summary>
    private static DateTimeOffset Now => TimeProvider.System.GetUtcNow();

    public TestContext TestContext { get; set; } = null!;

    private CancellationToken Ct => TestContext.CancellationToken;

    [TestMethod]
    public async Task AuditRetention_AsItsRole_DeletesOnlyExpiredEntries()
    {
        var old = await InsertAuditEntryAsync(Now.AddDays(-100), "someone");
        var recent = await InsertAuditEntryAsync(Now.AddDays(-1), "someone");
        await using var connection = await ConnectAsAsync(AppRuntimeRole.AuditRetention);

        var deleted = await AuditMaintenance.DeleteExpiredAsync(connection, Now.AddDays(-90), batchSize: 2, Ct);

        Assert.IsGreaterThanOrEqualTo(1L, deleted["orders"]);
        Assert.IsFalse(await AuditEntryExistsAsync(old));
        Assert.IsTrue(await AuditEntryExistsAsync(recent));
    }

    [TestMethod]
    [DataRow(AppRuntimeRole.AuditRetention, "UPDATE orders.AuditEntries SET Reason = N'rewritten' WHERE 1 = 0")]
    [DataRow(AppRuntimeRole.AuditRetention, "INSERT INTO orders.AuditEntries SELECT TOP (0) * FROM orders.AuditEntries")]
    [DataRow(AppRuntimeRole.AuditRetention, "SELECT COUNT(*) FROM orders.Orders")]
    [DataRow(AppRuntimeRole.AuditErase, "UPDATE orders.AuditEntries SET Changes = N'[]' WHERE 1 = 0")]
    [DataRow(AppRuntimeRole.AuditErase, "DELETE FROM orders.AuditEntries WHERE 1 = 0")]
    [DataRow(AppRuntimeRole.AuditErase, "SELECT Changes FROM orders.AuditEntries WHERE 1 = 0")]
    [DataRow(AppRuntimeRole.AuditErase, "SELECT COUNT(*) FROM orders.Orders")]
    public async Task AuditJobRole_OutsideItsJob_IsDenied(string role, string statement)
    {
        await using var connection = await ConnectAsAsync(role);
        await using var command = new SqlCommand(statement, connection);

        var denied = await Assert.ThrowsAsync<SqlException>(() => command.ExecuteNonQueryAsync(Ct));

        CollectionAssert.Contains(s_permissionDenied, denied.Number, denied.Message);
    }

    [TestMethod]
    public async Task AuditErase_AsItsRole_PseudonymisesOnlyThatActor()
    {
        var actor = ApiFactory.NewObjectId();
        var other = ApiFactory.NewObjectId();
        var asActor = await InsertAuditEntryAsync(Now, actor);
        var onBehalf = await InsertAuditEntryAsync(Now, "worker", onBehalfOf: actor);
        var untouched = await InsertAuditEntryAsync(Now, other);
        await using var connection = await ConnectAsAsync(AppRuntimeRole.AuditErase);

        var changed = await AuditMaintenance.EraseActorAsync(connection, actor, Ct);

        Assert.AreEqual(2L, changed["orders"]);
        Assert.AreEqual((AuditMaintenance.ErasedActor, (string?)null), await ActorsAsync(asActor));
        Assert.AreEqual(("worker", (string?)AuditMaintenance.ErasedActor), await ActorsAsync(onBehalf));
        Assert.AreEqual((other, (string?)null), await ActorsAsync(untouched));
    }

    [TestMethod]
    public async Task EnsureMembers_NewRole_LeavesThePreviousOne()
    {
        await using var connection = await ConnectAsAsync(AppRuntimeRole.Name);
        await using var revert = new SqlCommand("REVERT;", connection);
        await revert.ExecuteNonQueryAsync(Ct);

        await RuntimeRoleMembers.EnsureMembersAsync(connection, [new AppPrincipal { Name = _user, Role = AppRuntimeRole.AuditErase }], Ct);

        await using var check = new SqlCommand("SELECT IS_ROLEMEMBER(N'app_runtime', @user) * 10 + IS_ROLEMEMBER(N'audit_erase', @user)", connection);
        check.Parameters.AddWithValue("@user", _user);
        Assert.AreEqual(1, (int)(await check.ExecuteScalarAsync(Ct))!);
    }

    [TestMethod]
    public async Task Housekeeping_AsTheRuntimeRole_DeletesOnlyOldSentOutboxRowsAndExpiredIdempotencyKeys()
    {
        var oldSent = await InsertOutboxRowAsync(sentAt: Now.AddDays(-8));
        var recentSent = await InsertOutboxRowAsync(sentAt: Now.AddDays(-1));
        var unsent = await InsertOutboxRowAsync(sentAt: null, occurredAt: Now.AddDays(-30));
        var expiredKey = await InsertIdempotencyRecordAsync(Now.AddHours(-1));
        var liveKey = await InsertIdempotencyRecordAsync(Now.AddHours(1));
        await using var connection = await ConnectAsAsync(AppRuntimeRole.Name);

        await OutboxCleanup.DeleteSentAsync(connection, Now, batchSize: 1000, Ct);
        await IdempotencyCleanup.DeleteExpiredAsync(connection, Now, batchSize: 1000, Ct);

        Assert.IsFalse(await ExistsAsync("orders.OutboxMessages", "Id", oldSent));
        Assert.IsTrue(await ExistsAsync("orders.OutboxMessages", "Id", recentSent));
        Assert.IsTrue(await ExistsAsync("orders.OutboxMessages", "Id", unsent));
        Assert.IsFalse(await ExistsAsync("platform.IdempotencyRecords", "[Key]", expiredKey));
        Assert.IsTrue(await ExistsAsync("platform.IdempotencyRecords", "[Key]", liveKey));
    }

    [TestMethod]
    public async Task ExpireUnpaidOrders_OldPlacedOrder_IsCancelledAndAuditedAsTheJob()
    {
        var caller = ApiFactory.NewObjectId();
        var orderId = await PlaceOrderAsync(caller);
        await OrdersApi.QueryAsync(db => db.Database.ExecuteSqlAsync(
            $"UPDATE orders.Orders SET PlacedAt = DATEADD(day, -2, SYSDATETIMEOFFSET()) WHERE Id = {orderId}", Ct));
        var recent = await PlaceOrderAsync(caller);

        Assert.AreEqual(0, await RunJobAsync(Jobs.ExpireUnpaidOrdersJob.Name));

        var expired = await OrdersApi.QueryAsync(db => db.Orders.AsNoTracking().SingleAsync(o => o.Id == new OrderId(orderId), Ct));
        Assert.AreEqual(OrderStatus.Cancelled, expired.Status);
        var audit = await OrdersApi.QueryAsync(db => db.AuditEntries.SingleAsync(a => a.EntityId == orderId.ToString() && a.Action == "orders.order.cancelled", Ct));
        Assert.AreEqual(Jobs.ExpireUnpaidOrdersJob.Name, audit.ActorId);
        Assert.AreEqual("system", audit.ActorType);
        Assert.AreEqual(OrderStatus.Placed, (await OrdersApi.QueryAsync(db => db.Orders.AsNoTracking().SingleAsync(o => o.Id == new OrderId(recent), Ct))).Status);
    }

    private async Task<Guid> PlaceOrderAsync(string caller)
    {
        using var client = OrdersApi.Api.CreateUserClientAs(caller, OrdersPermissions.Write);
        using var response = await client.PlaceAsync(ct: Ct);
        return (await response.Content.ReadFromJsonAsync<OrderDto>(Ct))!.Id;
    }

    /// <summary>The module's job through its own registration, as the Worker's job host runs it.</summary>
    private async Task<int> RunJobAsync(string name)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = ApiFactory.TestingEnvironment });
        builder.Configuration.AddInMemoryCollection(OrdersApi.Sql.Settings);
        new OrdersModule().Jobs.Single(job => job.Name == name).Register(builder);
        using var host = builder.Build();
        await using var scope = host.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<IActorContext>().Use(new Actor(name, ActorType.System));
        return await scope.ServiceProvider.GetRequiredService<IJob>().RunAsync(Ct);
    }

    private string _user = "";

    /// <summary>A new database user in <paramref name="role"/>, impersonated on the returned connection.</summary>
    private async Task<SqlConnection> ConnectAsAsync(string role)
    {
        _user = $"job-{Guid.NewGuid():N}";
        // Not pooled: an impersonated connection can't be reset for reuse.
        var connection = new SqlConnection(new SqlConnectionStringBuilder(OrdersApi.Sql.ConnectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync(Ct);
        await using (var create = new SqlCommand($"CREATE USER [{_user}] WITHOUT LOGIN;", connection))
        {
            await create.ExecuteNonQueryAsync(Ct);
        }

        await RuntimeRoleMembers.EnsureMembersAsync(connection, [new AppPrincipal { Name = _user, Role = role }], Ct);
        await using (var impersonate = new SqlCommand($"EXECUTE AS USER = N'{_user}';", connection))
        {
            await impersonate.ExecuteNonQueryAsync(Ct);
        }

        return connection;
    }

    private async Task<Guid> InsertAuditEntryAsync(DateTimeOffset occurredAt, string actorId, string? onBehalfOf = null)
    {
        var id = Guid.CreateVersion7();
        await ExecuteAsync(
            """
            INSERT INTO orders.AuditEntries (Id, OccurredAt, Action, EntityType, EntityId, ActorId, ActorType, OnBehalfOfId, Changes)
            VALUES (@id, @at, N'orders.test', N'Order', @entity, @actor, N'user', @onBehalfOf, N'[]');
            """,
            ("@id", id), ("@at", occurredAt), ("@entity", Guid.NewGuid().ToString()), ("@actor", actorId), ("@onBehalfOf", (object?)onBehalfOf ?? DBNull.Value));
        return id;
    }

    private async Task<Guid> InsertOutboxRowAsync(DateTimeOffset? sentAt, DateTimeOffset? occurredAt = null)
    {
        var id = Guid.CreateVersion7();
        await ExecuteAsync(
            """
            INSERT INTO orders.OutboxMessages (Id, Type, Payload, OrderingKey, InitiatedBy, OccurredAt, SentAt, Attempts)
            VALUES (@id, N'orders.test.v1', N'{}', @key, N'test', @occurredAt, @sentAt, 0);
            """,
            ("@id", id), ("@key", id.ToString()), ("@occurredAt", occurredAt ?? sentAt ?? Now), ("@sentAt", (object?)sentAt ?? DBNull.Value));
        return id;
    }

    private async Task<string> InsertIdempotencyRecordAsync(DateTimeOffset expiresAt)
    {
        var key = Guid.NewGuid().ToString();
        await ExecuteAsync(
            """
            INSERT INTO platform.IdempotencyRecords (CallerId, [Key], RequestHash, State, LeaseUntil, ExpiresAt)
            VALUES (N'test', @key, REPLICATE(N'0', 64), N'Completed', @expiresAt, @expiresAt);
            """,
            ("@key", key), ("@expiresAt", expiresAt));
        return key;
    }

    private async Task<bool> AuditEntryExistsAsync(Guid id) => await ExistsAsync("orders.AuditEntries", "Id", id);

    private async Task<(string ActorId, string? OnBehalfOfId)> ActorsAsync(Guid id)
    {
        await using var connection = new SqlConnection(OrdersApi.Sql.ConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new SqlCommand("SELECT ActorId, OnBehalfOfId FROM orders.AuditEntries WHERE Id = @id", connection);
        command.Parameters.AddWithValue("@id", id);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        Assert.IsTrue(await reader.ReadAsync(Ct));
        return (reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1));
    }

    private async Task<bool> ExistsAsync(string table, string column, object value)
    {
        await using var connection = new SqlConnection(OrdersApi.Sql.ConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new SqlCommand($"SELECT COUNT(*) FROM {table} WHERE {column} = @value", connection);
        command.Parameters.AddWithValue("@value", value);
        return (int)(await command.ExecuteScalarAsync(Ct))! == 1;
    }

    private async Task ExecuteAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new SqlConnection(OrdersApi.Sql.ConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new SqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        await command.ExecuteNonQueryAsync(Ct);
    }
}
