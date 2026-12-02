using System.Diagnostics;
using System.Diagnostics.Metrics;
using Azure.Messaging.ServiceBus;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Starter.Messaging;

/// <summary>
/// Relays one module's outbox to its Service Bus topic (design-messaging.md). Exactly one replica relays a given
/// module at a time (<see cref="OutboxLock"/>), so rows go out in write order: <c>OccurredAt</c>, then <c>Id</c> as the
/// tiebreak. Guid v7 alone doesn't sort chronologically in SQL Server's <c>uniqueidentifier</c> order (phase 2).
/// A crash between the send and marking rows sent resends them; topic duplicate detection drops the copies within
/// its window, and the consumers' inboxes catch anything later.
/// </summary>
public sealed partial class OutboxRelay<TDbContext>(
    string module,
    string topic,
    ServiceBusClient client,
    IServiceScopeFactory scopes,
    IOptions<MessagingOptions> options,
    TimeProvider clock,
    ILogger<OutboxRelay<TDbContext>> logger) : BackgroundService
    where TDbContext : DbContext
{
    private static readonly ActivitySource s_activitySource = new(IntegrationEventDispatcher.TelemetryName);
    private static readonly Meter s_meter = new(IntegrationEventDispatcher.TelemetryName);
    private static readonly Counter<long> s_relayed = s_meter.CreateCounter<long>("starter.outbox.relayed", description: "Outbox rows sent to Service Bus.");

    private readonly MessagingOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await using var sender = client.CreateSender(topic);
        var connectionString = await ConnectionStringAsync(stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var held = await OutboxLock.TryAcquireAsync(connectionString, module, _options.RelayLockWait, stoppingToken);
                if (held is null)
                {
                    continue;   // another replica relays this module; keep waiting to take over
                }

                LogRelaying(logger, module, topic);
                while (!stoppingToken.IsCancellationRequested && await held.IsHeldAsync(stoppingToken))
                {
                    if (await RelayBatchAsync(sender, stoppingToken) < _options.RelayBatchSize)
                    {
                        await Task.Delay(_options.RelayPollInterval, clock, stoppingToken);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                LogRelayFailed(logger, exception, module);
                await Task.Delay(_options.RelayPollInterval, clock, stoppingToken);
            }
        }
    }

    /// <summary>
    /// Sends the oldest unsent rows (one batch) and marks them sent. A failed send marks nothing sent and records the
    /// error on the batch, so the same rows, in the same order, go out on the next attempt. Returns the rows sent.
    /// Call only while holding the module's <see cref="OutboxLock"/>.
    /// </summary>
    public async Task<int> RelayBatchAsync(ServiceBusSender sender, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sender);

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TDbContext>();
        var rows = await db.Set<OutboxMessage>()
            .Where(row => row.SentAt == null)
            .OrderBy(row => row.OccurredAt).ThenBy(row => row.Id)
            .Take(_options.RelayBatchSize)
            .ToListAsync(cancellationToken);
        if (rows.Count == 0)
        {
            return 0;
        }

        // The relay batches rows from many requests, so its span links to each row's trace instead of joining one.
        var links = rows.Select(row => ActivityContext.TryParse(row.TraceParent, null, out var context) ? new ActivityLink(context) : default)
            .Where(link => link.Context != default);
        using var activity = s_activitySource.StartActivity($"send {topic}", ActivityKind.Producer, parentContext: default, links: links);
        activity?.SetTag("messaging.destination.name", topic);
        activity?.SetTag("messaging.batch.message_count", rows.Count);

        try
        {
            await sender.SendMessagesAsync(rows.Select(OutboxMessageMapping.ToServiceBusMessage), cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            foreach (var row in rows)
            {
                row.Attempts++;
                row.LastError = exception.Message.Length > 2000 ? exception.Message[..2000] : exception.Message;
            }

            await db.SaveChangesAsync(CancellationToken.None);
            activity?.AddException(exception);
            throw;
        }

        var sentAt = clock.GetUtcNow();
        foreach (var row in rows)
        {
            row.Attempts++;
            row.SentAt = sentAt;
            row.LastError = null;
        }

        // Not cancellable: the messages are out, so record that even during shutdown, or they'd be resent.
        await db.SaveChangesAsync(CancellationToken.None);
        foreach (var subject in rows.GroupBy(row => row.Type))
        {
            s_relayed.Add(subject.Count(), new TagList { { "module", module }, { "subject", subject.Key } });
        }

        return rows.Count;
    }

    private async Task<string> ConnectionStringAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        cancellationToken.ThrowIfCancellationRequested();
        return scope.ServiceProvider.GetRequiredService<TDbContext>().Database.GetConnectionString()
            ?? throw new InvalidOperationException($"{typeof(TDbContext).Name} has no connection string.");
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "This replica now relays the {Module} outbox to topic {Topic}.")]
    private static partial void LogRelaying(ILogger logger, string module, string topic);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Relaying the {Module} outbox failed; retrying.")]
    private static partial void LogRelayFailed(ILogger logger, Exception exception, string module);
}
