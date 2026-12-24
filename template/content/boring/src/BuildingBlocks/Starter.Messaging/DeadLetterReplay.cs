using System.ComponentModel.DataAnnotations;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Starter.Messaging;

public sealed class DeadLetterReplayOptions
{
    public const string SectionName = "DeadLetterReplay";

    public const string DryRunSwitch = "--dry-run";

    public static IDictionary<string, string> SwitchMappings { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["--subscription"] = $"{SectionName}:{nameof(Subscription)}",
        ["--subject"] = $"{SectionName}:{nameof(Subject)}",
        ["--since"] = $"{SectionName}:{nameof(Since)}",
        ["--max"] = $"{SectionName}:{nameof(Max)}",
        [DryRunSwitch] = $"{SectionName}:{nameof(DryRun)}",
    };

    public static bool IsDryRunSwitch(string arg)
    {
        ArgumentNullException.ThrowIfNull(arg);
        var name = arg.TrimStart('-', '/');
        return name.Length < arg.Length
            && (name.Equals(DryRunSwitch.TrimStart('-'), StringComparison.OrdinalIgnoreCase)
                || name.Equals(SwitchMappings[DryRunSwitch], StringComparison.OrdinalIgnoreCase));
    }

    [Required]
    [RegularExpression(@"^[^/\s]+/[^/\s]+$", ErrorMessage = "Use --subscription <topic>/<subscription>.")]
    public string? Subscription { get; set; }

    public string? Subject { get; set; }

    public DateTimeOffset? Since { get; set; }

    [Range(1, 10_000)]
    public int Max { get; set; } = 100;

    public bool DryRun { get; set; }

    internal string Topic => Subscription![..Subscription!.IndexOf('/', StringComparison.Ordinal)];

    internal string SubscriptionName => Subscription![(Subscription!.IndexOf('/', StringComparison.Ordinal) + 1)..];
}

[OptionsValidator]
public sealed partial class DeadLetterReplayOptionsValidator : IValidateOptions<DeadLetterReplayOptions>;

public sealed partial class DeadLetterReplay(ServiceBusClient client, IOptions<DeadLetterReplayOptions> options, ILogger<DeadLetterReplay> logger)
{
    private const int BatchSize = 100;

    private static readonly TimeSpan s_receiveWait = TimeSpan.FromSeconds(5);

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
            var batch = await receiver.PeekMessagesAsync(BatchSize, from, cancellationToken);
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
        var held = new Dictionary<long, ServiceBusReceivedMessage>();
        var total = 0;
        var repeats = 0;
        try
        {
            while (total < settings.Max && repeats <= held.Count)
            {
                var batch = await receiver.ReceiveMessagesAsync(BatchSize, s_receiveWait, cancellationToken);
                if (batch.Count == 0)
                {
                    break;
                }

                foreach (var message in batch)
                {
                    if (total >= settings.Max || !Matches(message, settings))
                    {
                        repeats = held.ContainsKey(message.SequenceNumber) ? repeats + 1 : 0;
                        held[message.SequenceNumber] = message;
                        continue;
                    }

                    await sender.SendMessageAsync(TargetedCopy.For(message, settings.SubscriptionName), cancellationToken);
                    await receiver.CompleteMessageAsync(message, cancellationToken);
                    total++;
                    repeats = 0;
                    replayed[message.Subject ?? ""] = replayed.GetValueOrDefault(message.Subject ?? "") + 1;
                }
            }
        }
        finally
        {
            foreach (var (subject, count) in replayed)
            {
                LogReplayedSubject(logger, count, subject, settings.Subscription!);
            }

            LogDone(logger, "replayed", total, settings.Subscription!);
            await ReleaseAsync(receiver, held.Values);
        }

        return total;
    }

    private async Task ReleaseAsync(ServiceBusReceiver receiver, IEnumerable<ServiceBusReceivedMessage> messages)
    {
        foreach (var message in messages)
        {
            try
            {
                await receiver.AbandonMessageAsync(message, cancellationToken: CancellationToken.None);
            }
            catch (ServiceBusException exception) when (exception.Reason == ServiceBusFailureReason.MessageLockLost)
            {
            }
            catch (Exception exception)
            {
                LogReleaseStopped(logger, exception);
                return;
            }
        }
    }

    private static bool Matches(ServiceBusReceivedMessage message, DeadLetterReplayOptions settings) =>
        (settings.Subject is null || string.Equals(message.Subject, settings.Subject, StringComparison.Ordinal))
        && (settings.Since is null || message.EnqueuedTime >= settings.Since);

    [LoggerMessage(Level = LogLevel.Information, Message = "Would replay {MessageId} ({Subject}), dead-lettered for: {Reason}")]
    private static partial void LogWouldReplay(ILogger logger, string messageId, string? subject, string? reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Replayed {Count} {Subject} message(s) to {Subscription}.")]
    private static partial void LogReplayedSubject(ILogger logger, int count, string subject, string subscription);

    [LoggerMessage(Level = LogLevel.Information, Message = "Dead-letter replay {Outcome} {Count} message(s) for {Subscription}.")]
    private static partial void LogDone(ILogger logger, string outcome, int count, string subscription);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not release every dead letter this run left alone. The rest become available when their locks expire.")]
    private static partial void LogReleaseStopped(ILogger logger, Exception exception);
}
