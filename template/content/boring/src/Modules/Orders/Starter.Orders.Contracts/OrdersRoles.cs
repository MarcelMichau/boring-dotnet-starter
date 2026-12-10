namespace Starter.Orders.Contracts;

public static class OrdersRoles
{
    public const string Auditor = "Orders.Auditor";

    public static IReadOnlyList<string> All { get; } = [Auditor];
}
