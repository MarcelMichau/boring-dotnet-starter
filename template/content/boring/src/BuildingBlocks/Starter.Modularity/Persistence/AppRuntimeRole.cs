using System.ComponentModel.DataAnnotations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Options;

namespace Starter.Modularity.Persistence;

/// <summary>
/// SQL runtime access for app identities. The migration identity manages schema and permissions.
/// Three database roles; each identity joins exactly one (a DENY on its role would otherwise override another's GRANT):
/// <list type="bullet">
/// <item><c>app_runtime</c>: the API, the Worker and the jobs that work on module data. Read and write each module
/// schema; the audit tables are insert-only.</item>
/// <item><c>audit_retention</c>: the <c>audit-retention</c> job. <c>SELECT, DELETE</c> on the audit tables only.</item>
/// <item><c>audit_erase</c>: the <c>audit-erase</c> job. Reads and updates the actor columns of the audit tables only.</item>
/// </list>
/// (design-audit.md, "Who may write").
/// </summary>
public static class AppRuntimeRole
{
    public const string Name = "app_runtime";

    /// <summary>The audit-retention job's role.</summary>
    public const string AuditRetention = "audit_retention";

    /// <summary>The audit-erase job's role.</summary>
    public const string AuditErase = "audit_erase";

    private static readonly HashSet<string> s_roles = new(StringComparer.Ordinal) { Name, AuditRetention, AuditErase };

    public static void GrantRuntimeAccess(this MigrationBuilder migrationBuilder, string schema)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);
        migrationBuilder.Sql($"IF DATABASE_PRINCIPAL_ID(N'{Name}') IS NULL CREATE ROLE [{Name}];");
        migrationBuilder.Sql($"GRANT SELECT, INSERT, UPDATE, DELETE ON SCHEMA::{QuoteIdentifier(schema)} TO [{Name}];");
    }

    public static void RevokeRuntimeAccess(this MigrationBuilder migrationBuilder, string schema)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);
        migrationBuilder.Sql($"REVOKE SELECT, INSERT, UPDATE, DELETE ON SCHEMA::{QuoteIdentifier(schema)} FROM [{Name}];");
    }

    /// <summary>
    /// Each module's migration that creates its audit table: the apps may insert and read entries, never change them;
    /// the retention job may delete them and the erase job may pseudonymise their actor columns. Call after granting
    /// runtime access to the module's schema.
    /// </summary>
    public static void MakeAuditEntriesInsertOnly(this MigrationBuilder migrationBuilder, string schema)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);
        var table = $"{QuoteIdentifier(schema)}.[AuditEntries]";
        migrationBuilder.Sql($"DENY UPDATE, DELETE ON {table} TO [{Name}];");
        migrationBuilder.Sql($"IF DATABASE_PRINCIPAL_ID(N'{AuditRetention}') IS NULL CREATE ROLE [{AuditRetention}];");
        migrationBuilder.Sql($"GRANT SELECT, DELETE ON {table} TO [{AuditRetention}];");
        migrationBuilder.Sql($"IF DATABASE_PRINCIPAL_ID(N'{AuditErase}') IS NULL CREATE ROLE [{AuditErase}];");
        migrationBuilder.Sql($"GRANT SELECT ([Id], [ActorId], [OnBehalfOfId]), UPDATE ([ActorId], [OnBehalfOfId]) ON {table} TO [{AuditErase}];");
    }

    public static void RevokeAuditEntriesRestriction(this MigrationBuilder migrationBuilder, string schema)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);
        var table = $"{QuoteIdentifier(schema)}.[AuditEntries]";
        migrationBuilder.Sql($"REVOKE UPDATE, DELETE ON {table} FROM [{Name}];");
        migrationBuilder.Sql($"IF DATABASE_PRINCIPAL_ID(N'{AuditRetention}') IS NOT NULL REVOKE SELECT, DELETE ON {table} FROM [{AuditRetention}];");
        migrationBuilder.Sql($"IF DATABASE_PRINCIPAL_ID(N'{AuditErase}') IS NOT NULL REVOKE SELECT ([Id], [ActorId], [OnBehalfOfId]), UPDATE ([ActorId], [OnBehalfOfId]) ON {table} FROM [{AuditErase}];");
    }

    private static string QuoteIdentifier(string name) => $"[{name.Replace("]", "]]", StringComparison.Ordinal)}]";

    /// <summary>
    /// Reconciles each runtime database user's SID with its managed identity's client ID, then adds it to its role
    /// (<see cref="AppPrincipal.Role"/>) and removes it from the other two.
    /// </summary>
    public static async Task EnsureMembersAsync(SqlConnection connection, IEnumerable<AppPrincipal> principals, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(principals);

        foreach (var principal in principals)
        {
            if (!s_roles.Contains(principal.Role))
            {
                throw new InvalidOperationException($"'{principal.Role}' is not a runtime role ({string.Join(", ", s_roles)}).");
            }

            var others = string.Join(Environment.NewLine, s_roles.Where(role => role != principal.Role).Select(role => $"""
                IF ISNULL(IS_ROLEMEMBER(N'{role}', @name), 0) = 1
                BEGIN
                    SET @statement = N'ALTER ROLE [{role}] DROP MEMBER ' + QUOTENAME(@name);
                    EXEC (@statement);
                END
                """));
            await using var command = new SqlCommand(
                $"""
                SET XACT_ABORT ON;
                BEGIN TRANSACTION;
                DECLARE @statement NVARCHAR(MAX);
                IF @clientId IS NOT NULL
                BEGIN
                    DECLARE @sid VARBINARY(16) = CONVERT(VARBINARY(16), CONVERT(UNIQUEIDENTIFIER, @clientId));
                    IF EXISTS (SELECT 1 FROM sys.database_principals WHERE name = @name AND type = 'E' AND sid <> @sid)
                    BEGIN
                        SET @statement = N'DROP USER ' + QUOTENAME(@name);
                        EXEC (@statement);
                    END
                    IF EXISTS (SELECT 1 FROM sys.database_principals WHERE name = @name AND type <> 'E')
                    BEGIN
                        THROW 50001, 'The runtime identity name belongs to a non-Entra database principal.', 1;
                    END
                    IF DATABASE_PRINCIPAL_ID(@name) IS NULL
                    BEGIN
                        SET @statement = N'CREATE USER ' + QUOTENAME(@name) + N' WITH SID = ' + CONVERT(NVARCHAR(40), @sid, 1) + N', TYPE = E';
                        EXEC (@statement);
                    END
                END
                IF IS_ROLEMEMBER(N'db_owner', @name) = 1
                BEGIN
                    SET @statement = N'ALTER ROLE [db_owner] DROP MEMBER ' + QUOTENAME(@name);
                    EXEC (@statement);
                END
                {others}
                IF DATABASE_PRINCIPAL_ID(N'{principal.Role}') IS NULL
                BEGIN
                    SET @statement = N'CREATE ROLE [{principal.Role}]';
                    EXEC (@statement);
                END
                IF ISNULL(IS_ROLEMEMBER(N'{principal.Role}', @name), 0) = 0
                BEGIN
                    SET @statement = N'ALTER ROLE [{principal.Role}] ADD MEMBER ' + QUOTENAME(@name);
                    EXEC (@statement);
                END
                COMMIT TRANSACTION;
                """,
                connection);
            command.Parameters.AddWithValue("@name", principal.Name);
            command.Parameters.AddWithValue("@clientId", (object?)principal.ClientId ?? DBNull.Value);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }
}

/// <summary>An app identity's database user: its managed identity's name and client ID (wired by the AppHost).</summary>
public sealed class AppPrincipal
{
    [Required]
    public string Name { get; set; } = "";

    public string? ClientId { get; set; }

    /// <summary>The database role it joins: <c>app_runtime</c> (default), <c>audit_retention</c> or <c>audit_erase</c>.</summary>
    public string Role { get; set; } = AppRuntimeRole.Name;
}

/// <summary>The MigrationService's database settings, bound to <c>Database</c>.</summary>
public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    /// <summary>The app identities that join <see cref="AppRuntimeRole"/>. Empty locally and in tests (sa is sysadmin).</summary>
    [ValidateEnumeratedItems]
    public List<AppPrincipal> AppPrincipals { get; set; } = [];
}

[OptionsValidator]
internal sealed partial class DatabaseOptionsValidator : IValidateOptions<DatabaseOptions>;
