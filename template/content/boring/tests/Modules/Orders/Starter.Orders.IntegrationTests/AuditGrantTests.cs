using Microsoft.Data.SqlClient;
using Starter.Modularity.Persistence;
using Starter.Platform.Persistence;

namespace Starter.Orders.IntegrationTests;

/// <summary>
/// The audit trail is insert-only for app identities (design-audit.md, design-testing.md layer 6): a database user in
/// the app_runtime role can read and insert audit entries and cannot change them or their permissions.
/// </summary>
[TestClass]
public sealed class AuditGrantTests
{
    private const int PermissionDenied = 229;

    public TestContext TestContext { get; set; } = null!;

    private CancellationToken Ct => TestContext.CancellationToken;

    [TestMethod]
    [DataRow("SELECT COUNT(*) FROM orders.AuditEntries")]
    [DataRow("INSERT INTO orders.AuditEntries SELECT TOP (0) * FROM orders.AuditEntries")]
    public async Task AppIdentity_ReadOrInsertAuditEntries_IsAllowed(string statement)
    {
        await using var connection = await AppIdentityAsync();

        await ExecuteAsAppAsync(connection, statement);
    }

    [TestMethod]
    [DataRow("UPDATE orders.AuditEntries SET Reason = N'rewritten' WHERE 1 = 0")]
    [DataRow("DELETE FROM orders.AuditEntries WHERE 1 = 0")]
    public async Task AppIdentity_UpdateOrDeleteAuditEntries_IsDenied(string statement)
    {
        await using var connection = await AppIdentityAsync();

        var denied = await Assert.ThrowsAsync<SqlException>(() => ExecuteAsAppAsync(connection, statement));

        Assert.AreEqual(PermissionDenied, denied.Number);
    }

    [TestMethod]
    public async Task EnsureMembers_RunTwice_IsIdempotent()
    {
        await using var connection = await AppIdentityAsync();   // joined once already

        await RuntimeRoleMembers.EnsureMembersAsync(connection, [new AppPrincipal { Name = _user }], Ct);

        await using var check = new SqlCommand($"SELECT IS_ROLEMEMBER(N'{AppRuntimeRole.Name}', @user)", connection);
        check.Parameters.AddWithValue("@user", _user);
        Assert.AreEqual(1, (int)(await check.ExecuteScalarAsync(Ct))!);
    }

    [TestMethod]
    public async Task EnsureMembers_ExistingDatabaseOwner_LosesSchemaManagementAccess()
    {
        await using var connection = await AppIdentityAsync();
        await using var elevate = new SqlCommand($"ALTER ROLE db_owner ADD MEMBER [{_user}];", connection);
        await elevate.ExecuteNonQueryAsync(Ct);

        await RuntimeRoleMembers.EnsureMembersAsync(connection, [new AppPrincipal { Name = _user }], Ct);

        await using var check = new SqlCommand("SELECT IS_ROLEMEMBER(N'db_owner', @user)", connection);
        check.Parameters.AddWithValue("@user", _user);
        Assert.AreEqual(0, (int)(await check.ExecuteScalarAsync(Ct))!);
    }

    [TestMethod]
    public async Task EnsureMembers_ManagedIdentityNameCollidesWithSqlUser_LeavesTheExistingUser()
    {
        await using var connection = await AppIdentityAsync();

        var collision = await Assert.ThrowsAsync<SqlException>(() =>
            RuntimeRoleMembers.EnsureMembersAsync(connection, [new AppPrincipal { Name = _user, ClientId = Guid.NewGuid().ToString() }], Ct));

        Assert.AreEqual(50001, collision.Number);
        await ExecuteAsAppAsync(connection, "SELECT COUNT(*) FROM orders.AuditEntries");
    }

    private string _user = "";

    /// <summary>A database user standing in for a managed identity, joined by the MigrationService's code.</summary>
    private async Task<SqlConnection> AppIdentityAsync()
    {
        _user = $"app-{Guid.NewGuid():N}";
        var connection = new SqlConnection(OrdersApi.Sql.ConnectionString);
        await connection.OpenAsync(Ct);
        await using (var create = new SqlCommand($"CREATE USER [{_user}] WITHOUT LOGIN;", connection))
        {
            await create.ExecuteNonQueryAsync(Ct);
        }

        await RuntimeRoleMembers.EnsureMembersAsync(connection, [new AppPrincipal { Name = _user }], Ct);
        return connection;
    }

    private async Task ExecuteAsAppAsync(SqlConnection connection, string statement)
    {
        await using var command = new SqlCommand($"EXECUTE AS USER = N'{_user}'; BEGIN TRY {statement}; END TRY BEGIN CATCH REVERT; THROW; END CATCH; REVERT;", connection);
        await command.ExecuteNonQueryAsync(Ct);
    }
}
