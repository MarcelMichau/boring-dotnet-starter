using System.ComponentModel.DataAnnotations;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Starter.Messaging;

/// <summary>
/// What <c>job dlq-replay</c> replays, from its command line (design-messaging.md, "Dead-letter replay job"):
/// <c>--subscription orders/billing [--subject orders.order-placed.v1] [--since 2026-12-01T00:00Z] [--max 100] [--dry-run]</c>.
/// </summary>
public sealed class DeadLetterReplayOptions
{
    public const string SectionName = "DeadLetterReplay";

    /// <summary>The command-line switches, mapped onto this section.</summary>
    public static IDictionary<string, string> SwitchMappings { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["--subscription"] = $"{SectionName}:{nameof(Subscription)}",
        ["--subject"] = $"{SectionName}:{nameof(Subject)}",
        ["--since"] = $"{SectionName}:{nameof(Since)}",
        ["--max"] = $"{SectionName}:{nameof(Max)}",
        ["--dry-run"] = $"{SectionName}:{nameof(DryRun)}",
    };

    /// <summary><c>&lt;topic&gt;/&lt;subscription&gt;</c>: the subscription whose dead letters to replay, to it alone.</summary>
    [Required]
    [RegularExpression(@"^[^/\s]+/[^/\s]+$", ErrorMessage = "Use --subscription <topic>/<subscription>.")]
    public string? Subscription { get; set; }

    /// <summary>Only messages with this subject.</summary>
    public string? Subject { get; set; }

    /// <summary>Only messages enqueued at or after this time.</summary>
    public DateTimeOffset? Since { get; set; }

    [Range(1, 10_000)]
    public int Max { get; set; } = 100;

    /// <summary>List what would be replayed; change nothing.</summary>
    public bool DryRun { get; set; }

    internal string Topic => Subscription![..Subscription!.IndexOf('/', StringComparison.Ordinal)];

    internal string SubscriptionName => Subscription![(Subscription!.IndexOf('/', StringComparison.Ordinal) + 1)..];
}

[OptionsValidator]
public sealed partial class DeadLetterReplayOptionsValidator : IValidateOptions<DeadLetterReplayOptions>;

/// <summary>
/// Replays one subscription's dead letters (design-messaging.md): each matching message is sent to the topic again
/// as a copy with a new <c>MessageId</c>, <c>ReplayTo</c> = the subscription and <c>OriginalMessageId</c> = the first
/// message's ID (the consumer's inbox key, so a message already handled is completed as a duplicate), with the same
/// body, subject, session and application properties; then the dead letter is completed. The subscriptions' SQL filters
/// let a replay through to its target only. Messages that don't match the filters are left in the dead-letter queue.
/// </summary>
public sealed partial class DeadLetterReplay(ServiceBusClient client, IOptions<DeadLetterReplayOptions> options, ILogger<DeadLetterReplay> logger)
{
    private static readonly TimeSpan s_receiveWait = TimeSpan.FromSeconds(5);

    /// <summary>Returns the number of messages replayed (or, in a dry run, that would be).</summary>
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        await using var receiver = client.CreateReceiver(settings.Topic, settings.SubscriptionName, new ServiceBusReceiverOptions
        {
            SubQueue = SubQueue.DeadLetter,
            ReceiveMode = ServiceBusReceiveMode.PeekLock,
        });

        return settings.DryRun
            ? await ListAsync(receiver, settings, cancellationToken)
            : await ReplayAsync(receiver, settings, cancellationToken);
    }

    private async Task<int> ListAsync(ServiceBusReceiver receiver, DeadLetterReplayOptions settings, CancellationToken cancellationToken)
    {
        var matched = 0;
        long? from = null;
        while (matched < settings.Max)
        {
            var batch = await receiver.PeekMessagesAsync(100, from, cancellationToken);
            if (batch.Count == 0)
            {
                break;
            }

            foreach (var message in batch.Where(m => Matches(m, settings)).Take(settings.Max - matched))
            {
                matched++;
                LogWouldReplay(logger, message.MessageId, message.Subject, message.DeadLetterReason);
            }

            from = batch[^1].SequenceNumber + 1;
        }

        LogDone(logger, "would replay", matched, settings.Subscription!);
        return matched;
    }

    private async Task<int> ReplayAsync(ServiceBusReceiver receiver, DeadLetterReplayOptions settings, CancellationToken cancellationToken)
    {
        await using var sender = client.CreateSender(settings.Topic);
        var replayed = new Dictionary<string, int>(StringComparer.Ordinal);
        var seen = new HashSet<long>();
        var total = 0;
        while (total < settings.Max)
        {
            var batch = await receiver.ReceiveMessagesAsync(Math.Min(100, settings.Max - total), s_receiveWait, cancellationToken);
            if (batch.Count == 0 || batch.All(message => seen.Contains(message.SequenceNumber)))
            {
                break;   // empty, or only messages this run already left alone
            }

            foreach (var message in batch)
            {
                if (!seen.Add(message.SequenceNumber) || !Matches(message, settings) || total >= settings.Max)
                {
                    await receiver.AbandonMessageAsync(message, cancellationToken: cancellationToken);
                    continue;
                }

                await sender.SendMessageAsync(Copy(message, settings.SubscriptionName), cancellationToken);
                await receiver.CompleteMessageAsync(message, cancellationToken);
                total++;
                replayed[message.Subject ?? ""] = replayed.GetValueOrDefault(message.Subject ?? "") + 1;
            }
        }

        foreach (var (subject, count) in replayed)
        {
            LogReplayedSubject(logger, count, subject, settings.Subscription!);
        }

        LogDone(logger, "replayed", total, settings.Subscription!);
        return total;
    }

    private static bool Matches(ServiceBusReceivedMessage message, DeadLetterReplayOptions settings) =>
        (settings.Subject is null || string.Equals(message.Subject, settings.Subject, StringComparison.Ordinal))
        && (settings.Since is null || message.EnqueuedTime >= settings.Since);

    /// <summary>The copy sent to the topic for one subscription. Also the replay a system test sends by hand.</summary>
    public static ServiceBusMessage Copy(ServiceBusReceivedMessage deadLetter, string subscription)
    {
        ArgumentNullException.ThrowIfNull(deadLetter);
        var copy = new ServiceBusMessage(deadLetter.Body)
        {
            MessageId = Guid.CreateVersion7().ToString(),
            Subject = deadLetter.Subject,
            SessionId = deadLetter.SessionId,
            ContentType = deadLetter.ContentType,
            CorrelationId = deadLetter.CorrelationId,
        };
        foreach (var (key, value) in deadLetter.ApplicationProperties.Where(p => !p.Key.StartsWith("DeadLetter", StringComparison.Ordinal)))
        {
            copy.ApplicationProperties[key] = value;
        }

        copy.ApplicationProperties[MessageProperties.ReplayTo] = subscription;
        copy.ApplicationProperties[MessageProperties.OriginalMessageId] =
            deadLetter.ApplicationProperties.TryGetValue(MessageProperties.OriginalMessageId, out var original) && original is string id
                ? id
                : deadLetter.MessageId;
        return copy;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Would replay {MessageId} ({Subject}), dead-lettered for: {Reason}")]
    private static partial void LogWouldReplay(ILogger logger, string messageId, string? subject, string? reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Replayed {Count} {Subject} message(s) to {Subscription}.")]
    private static partial void LogReplayedSubject(ILogger logger, int count, string subject, string subscription);

    [LoggerMessage(Level = LogLevel.Information, Message = "Dead-letter replay {Outcome} {Count} message(s) for {Subscription}.")]
    private static partial void LogDone(ILogger logger, string outcome, int count, string subscription);
}
