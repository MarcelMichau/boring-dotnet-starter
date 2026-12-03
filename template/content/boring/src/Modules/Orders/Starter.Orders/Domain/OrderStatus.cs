namespace Starter.Orders.Domain;

internal enum OrderStatus
{
    Placed,
    Confirmed,
    Cancelled,
    //#if (workflows)

    /// <summary>Set by the fulfilment workflow (Workflows/FulfilOrderOrchestration.cs) after confirmation.</summary>
    Shipped,
    //#endif
}
