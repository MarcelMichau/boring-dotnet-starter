using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace Starter.Messaging;

/// <summary>The Worker's messaging settings, bound to <c>Messaging</c> and validated on start.</summary>
public sealed class MessagingOptions
{
    public const string SectionName = "Messaging";

    /// <summary>
    /// The audit and telemetry actor ID of the host handling messages: its managed identity's object ID in Azure (the
    /// AppHost sets <c>Messaging__ActorId</c>), the host's application name when unset (local runs, tests).
    /// </summary>
    public string? ActorId { get; set; }

    /// <summary>How often a relay polls for unsent outbox rows when the last batch wasn't full.</summary>
    [Range(typeof(TimeSpan), "00:00:00.010", "00:01:00")]
    public TimeSpan RelayPollInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Rows relayed per batch.</summary>
    [Range(1, 1000)]
    public int RelayBatchSize { get; set; } = 100;

    /// <summary>How long a relay waits for its module's lock before checking for shutdown and trying again.</summary>
    [Range(typeof(TimeSpan), "00:00:01", "00:05:00")]
    public TimeSpan RelayLockWait { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Messages handled at once per subscription (sessions at once, on an ordered subscription).</summary>
    [Range(1, 100)]
    public int MaxConcurrency { get; set; } = 8;
}

[OptionsValidator]
internal sealed partial class MessagingOptionsValidator : IValidateOptions<MessagingOptions>;
