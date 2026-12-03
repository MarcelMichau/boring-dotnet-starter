namespace Starter.ModuleName.Contracts;

/// <summary>
/// The ModuleName module's permissions. Each is a delegated scope for users and, with <c>.All</c> appended, an app role
/// for services. The AppHost turns them into the API app registration's scopes and app roles (design-api-pipeline.md).
/// </summary>
public static class ModuleNamePermissions
{
    public const string Read = "ModuleName.Read";
    public const string Write = "ModuleName.Write";

    /// <summary>Audit access is separate from data access (design-audit.md).</summary>
    public const string AuditRead = "ModuleName.Audit.Read";

    public static IReadOnlyList<string> All { get; } = [Read, Write, AuditRead];
}
