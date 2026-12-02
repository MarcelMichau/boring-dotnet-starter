namespace Starter.Messaging;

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

/// <summary>Handles one integration event type. Idempotency comes from the inbox, not the handler.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1711", Justification = "The name used throughout design-messaging.md; not a .NET event handler delegate.")]
public interface IIntegrationEventHandler<in TEvent> where TEvent : IIntegrationEvent
{
    /// <summary>Makes the change on the module's DbContext without saving; the dispatcher saves it with the inbox row.</summary>
    Task<HandleResult> HandleAsync(TEvent integrationEvent, CancellationToken cancellationToken);
}

/// <summary>The handler made its change.</summary>
public sealed record Handled;

/// <summary>A transient condition; the message is abandoned and redelivered.</summary>
public sealed record RetryLater(string Reason);

/// <summary>The message can never be handled; it is dead-lettered with this reason.</summary>
public sealed record Poison(string Reason);

/// <summary>What a handler reports.</summary>
public union HandleResult(Handled, RetryLater, Poison);

/// <summary>The message was already handled by this handler (inbox hit); just complete it.</summary>
public sealed record Duplicate;

/// <summary>What the dispatcher reports to the processor: complete, complete, abandon or dead-letter.</summary>
public union DispatchOutcome(Handled, Duplicate, RetryLater, Poison);

/// <summary>A received message, independent of the transport (tests fabricate these).</summary>
/// <param name="MessageId">Service Bus <c>MessageId</c> (the outbox row ID).</param>
/// <param name="Subject">The event's subject.</param>
/// <param name="Body">JSON body.</param>
/// <param name="InitiatedBy">The <c>initiated-by</c> application property.</param>
/// <param name="OriginalMessageId">Set on replays; the inbox key then stays the original ID.</param>
/// <param name="TraceParent">W3C trace context captured when the outbox row was written.</param>
public sealed record IncomingMessage(
    string MessageId,
    string Subject,
    ReadOnlyMemory<byte> Body,
    string? InitiatedBy,
    string? OriginalMessageId = null,
    string? TraceParent = null)
{
    public string InboxKey => OriginalMessageId ?? MessageId;
}
