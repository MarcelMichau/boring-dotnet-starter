namespace Starter.Orders.Contracts;

public static class OrdersPermissions
{
    public const string Read = "Orders.Read";
    public const string Write = "Orders.Write";

    public const string AuditRead = "Orders.Audit.Read";

    public static IReadOnlyList<string> All { get; } = [Read, Write, AuditRead];
}
