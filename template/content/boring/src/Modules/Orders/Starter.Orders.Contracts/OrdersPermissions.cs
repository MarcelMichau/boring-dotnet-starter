namespace Starter.Orders.Contracts;

/// <summary>
/// The Orders module's permissions. Each is a delegated scope for users and, with <c>.All</c> appended, an app role for
/// services. They also feed the Entra app registration Bicep (design-api-pipeline.md).
/// </summary>
public static class OrdersPermissions
{
    public const string Read = "Orders.Read";
    public const string Write = "Orders.Write";

    /// <summary>Audit access is separate from data access (design-audit.md).</summary>
    public const string AuditRead = "Orders.Audit.Read";

    public static IReadOnlyList<string> All { get; } = [Read, Write, AuditRead];
}
