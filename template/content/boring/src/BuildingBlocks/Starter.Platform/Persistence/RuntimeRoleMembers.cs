using System.ComponentModel.DataAnnotations;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using Starter.Modularity.Persistence;

namespace Starter.Platform.Persistence;

/// <summary>
/// Joins the app and job identities' database users to their runtime role (<see cref="AppRuntimeRole"/>; the
/// MigrationService does it after the migrations, design-audit.md, "Who may write").
/// </summary>
public static class RuntimeRoleMembers
{
    private static readonly HashSet<string> s_roles = new(StringComparer.Ordinal) { AppRuntimeRole.Name, AppRuntimeRole.AuditRetention, AppRuntimeRole.AuditErase };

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
