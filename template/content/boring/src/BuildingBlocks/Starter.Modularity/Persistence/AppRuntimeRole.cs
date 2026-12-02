using System.ComponentModel.DataAnnotations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Options;

namespace Starter.Modularity.Persistence;

/// <summary>
/// SQL runtime access for app identities. The migration identity manages schema and permissions.
/// </summary>
public static class AppRuntimeRole
{
    public const string Name = "app_runtime";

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
    /// Each module's migration that creates its audit table: the apps may insert and read entries, never change them.
    /// Call after granting runtime access to the module's schema.
    /// </summary>
    public static void MakeAuditEntriesInsertOnly(this MigrationBuilder migrationBuilder, string schema)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);
        migrationBuilder.Sql($"DENY UPDATE, DELETE ON {QuoteIdentifier(schema)}.[AuditEntries] TO [{Name}];");
    }

    public static void RevokeAuditEntriesRestriction(this MigrationBuilder migrationBuilder, string schema)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);
        migrationBuilder.Sql($"REVOKE UPDATE, DELETE ON {QuoteIdentifier(schema)}.[AuditEntries] FROM [{Name}];");
    }

    private static string QuoteIdentifier(string name) => $"[{name.Replace("]", "]]", StringComparison.Ordinal)}]";

    /// <summary>
    /// Reconciles each runtime database user's SID with its managed identity's client ID, then adds it to the role.
    /// </summary>
    public static async Task EnsureMembersAsync(SqlConnection connection, IEnumerable<AppPrincipal> principals, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(principals);

        foreach (var principal in principals)
        {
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
                IF ISNULL(IS_ROLEMEMBER(N'{Name}', @name), 0) = 0
                BEGIN
                    SET @statement = N'ALTER ROLE [{Name}] ADD MEMBER ' + QUOTENAME(@name);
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
