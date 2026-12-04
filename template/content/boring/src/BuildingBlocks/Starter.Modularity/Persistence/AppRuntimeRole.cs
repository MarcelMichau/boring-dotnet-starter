using Microsoft.EntityFrameworkCore.Migrations;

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
}
