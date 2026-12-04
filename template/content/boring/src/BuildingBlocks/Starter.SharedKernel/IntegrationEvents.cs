namespace Starter.SharedKernel;

/// <summary>
/// An event one module publishes for others (and itself) through the outbox and Service Bus. Lives in a module's
/// <c>.Contracts</c> project; the type name ends in a version suffix (<c>OrderPlacedV1</c>) (design-messaging.md).
/// </summary>
public interface IIntegrationEvent
{
    /// <summary>The Service Bus <c>Subject</c>, e.g. <c>orders.order-placed.v1</c>.</summary>
    static abstract string Subject { get; }

    /// <summary>The aggregate ID; becomes the <c>SessionId</c> so consumers can opt into ordering.</summary>
    string OrderingKey { get; }
}
