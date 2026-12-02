namespace Starter.Messaging;

/// <summary>
/// A module's static messaging description: the topic it publishes to and the subscriptions it consumes. The AppHost
/// declares the Service Bus topology from these (emulator locally, Azure in dev/prod), the Worker starts one processor
/// per subscription, and an architecture test checks every handler is covered (design-messaging.md).
/// </summary>
/// <param name="Topic">The module's own topic; it is the only publisher to it.</param>
/// <param name="Subscriptions">The subscriptions this module consumes, on its own or other modules' topics.</param>
public sealed record MessagingDescription(string Topic, IReadOnlyList<SubscriptionDescription> Subscriptions);

/// <summary>One consuming module's subscription on a topic.</summary>
/// <param name="Topic">The publishing module's topic.</param>
/// <param name="Name">The consuming module's name (also its dispatcher module key).</param>
/// <param name="Subjects">The subjects its SQL filter lets through (<c>sys.Label IN (...)</c>).</param>
/// <param name="Ordered">Opt-in ordering: a session-enabled subscription.</param>
public sealed record SubscriptionDescription(string Topic, string Name, IReadOnlyList<string> Subjects, bool Ordered = false)
{
    /// <summary>
    /// The subscription's SQL filter: the subjects this module handles (<c>sys.Label</c> is the broker name for
    /// <c>ServiceBusMessage.Subject</c>), and replays addressed to this module only. A subscription with no subjects
    /// matches nothing. One expression, shared by the emulator configuration and the Azure provisioning (S07).
    /// </summary>
    public string SqlFilter => Subjects.Count == 0
        ? "1 = 0"
        : $"sys.Label IN ({string.Join(", ", Subjects.Select(Quote))}) AND (ReplayTo IS NULL OR ReplayTo = {Quote(Name)})";

    private static string Quote(string value) => $"'{value.Replace("'", "''", StringComparison.Ordinal)}'";
}
