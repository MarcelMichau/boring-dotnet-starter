namespace Starter.Messaging;

/// <summary>An integration event waiting to be relayed, in the publishing module's schema (design-messaging.md).</summary>
public sealed class OutboxMessage
{
    /// <summary>Guid version 7; becomes the Service Bus <c>MessageId</c>.</summary>
    public Guid Id { get; init; }

    /// <summary>The subject, e.g. <c>orders.order-placed.v1</c>.</summary>
    public required string Type { get; init; }

    public required string Payload { get; init; }

    /// <summary>The aggregate ID; becomes the <c>SessionId</c>.</summary>
    public required string OrderingKey { get; init; }

    /// <summary><c>oid</c> of the actor whose request caused the event; becomes <c>initiated-by</c>.</summary>
    public required string InitiatedBy { get; init; }

    public DateTimeOffset OccurredAt { get; init; }

    /// <summary>W3C trace context at write time, so the trace continues across the hop.</summary>
    public string? TraceParent { get; init; }

    public DateTimeOffset? SentAt { get; set; }

    public int Attempts { get; set; }

    public string? LastError { get; set; }
}

/// <summary>A message a consuming module has handled; the primary key makes handling effectively-once.</summary>
public sealed class InboxMessage
{
    /// <summary><c>OriginalMessageId ?? MessageId</c>.</summary>
    public required string MessageId { get; init; }

    public required string Handler { get; init; }

    public DateTimeOffset ProcessedAt { get; init; }
}
