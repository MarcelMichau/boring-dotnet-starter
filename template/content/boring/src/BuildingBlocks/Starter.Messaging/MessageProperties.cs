using System.Diagnostics;
using Azure.Messaging.ServiceBus;

namespace Starter.Messaging;

/// <summary>The application properties a message carries besides the standard ones (design-messaging.md, "Message format").</summary>
public static class MessageProperties
{
    /// <summary>The <c>oid</c> of the actor whose request started the chain of work.</summary>
    public const string InitiatedBy = "initiated-by";

    /// <summary>W3C trace context from when the outbox row was written.</summary>
    public const string TraceParent = "traceparent";

    /// <summary>Replays only: the one subscription (consuming module) the copy is for.</summary>
    public const string ReplayTo = "ReplayTo";

    /// <summary>Replays only: the dead-lettered message's ID, which stays the inbox key.</summary>
    public const string OriginalMessageId = "OriginalMessageId";
}

/// <summary>Outbox row → Service Bus message.</summary>
public static class OutboxMessageMapping
{
    /// <summary>Plain Service Bus properties, no CloudEvents (design-messaging.md, "Message format").</summary>
    public static ServiceBusMessage ToServiceBusMessage(this OutboxMessage row)
    {
        ArgumentNullException.ThrowIfNull(row);

        var message = new ServiceBusMessage(BinaryData.FromString(row.Payload))
        {
            MessageId = row.Id.ToString(),
            Subject = row.Type,
            ContentType = "application/json",
            SessionId = row.OrderingKey,
            CorrelationId = ActivityContext.TryParse(row.TraceParent, null, out var context) ? context.TraceId.ToString() : null,
        };
        message.ApplicationProperties[MessageProperties.InitiatedBy] = row.InitiatedBy;
        if (row.TraceParent is not null)
        {
            message.ApplicationProperties[MessageProperties.TraceParent] = row.TraceParent;
        }

        return message;
    }
}
