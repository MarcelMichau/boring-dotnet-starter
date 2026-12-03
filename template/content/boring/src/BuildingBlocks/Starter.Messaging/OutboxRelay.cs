using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Azure.Messaging.ServiceBus;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenTelemetry;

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

    // Backlog per module, measured by the replica that holds the module's relay lock (the others report nothing for it).
    private static readonly ConcurrentDictionary<string, Backlog> s_backlog = new(StringComparer.Ordinal);
    private static readonly ObservableGauge<long> s_pending = s_meter.CreateObservableGauge(
        "starter.outbox.pending", () => s_backlog.Select(entry => new Measurement<long>(entry.Value.Pending, new KeyValuePair<string, object?>("module", entry.Key))),
        description: "Unsent outbox rows.");
    private static readonly ObservableGauge<double> s_oldestAge = s_meter.CreateObservableGauge(
        "starter.outbox.oldest_pending_age", () => s_backlog.Select(entry => new Measurement<double>(entry.Value.OldestAgeSeconds, new KeyValuePair<string, object?>("module", entry.Key))),
        unit: "s", description: "Age of the oldest unsent outbox row (alert #4, outbox stuck).");

    private static readonly TimeSpan s_backlogInterval = TimeSpan.FromSeconds(15);

    private readonly MessagingOptions _options = options.Value;
    private DateTimeOffset _backlogMeasuredAt = DateTimeOffset.MinValue;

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
                try
                {
                    while (!stoppingToken.IsCancellationRequested && await held.IsHeldAsync(stoppingToken))
                    {
                        var sent = await RelayBatchAsync(sender, stoppingToken);
                        await MeasureBacklogAsync(stoppingToken);
                        if (sent == 0)
                        {
                            await Task.Delay(_options.RelayPollInterval, clock, stoppingToken);
                        }
                    }
                }
                finally
                {
                    s_backlog.TryRemove(module, out _);   // the next lock holder reports it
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
        List<OutboxMessage> rows;
        using (SuppressInstrumentationScope.Begin())   // a poll every second would otherwise export a trace every second
        {
            rows = await db.Set<OutboxMessage>()
                .Where(row => row.SentAt == null)
                .OrderBy(row => row.OccurredAt).ThenBy(row => row.Id)
                .Take(_options.RelayBatchSize)
                .ToListAsync(cancellationToken);
        }

        if (rows.Count == 0)
        {
            return 0;
        }

        try
        {
            using var batch = await sender.CreateMessageBatchAsync(cancellationToken);
            foreach (var row in rows)
            {
                if (!batch.TryAddMessage(OutboxMessageMapping.ToServiceBusMessage(row)))
                {
                    break;
                }
            }

            // Keep the oldest prefix that fits the broker's batch size. Premium can accept an individual message
            // larger than the batch limit, so try sending it alone when the first message does not fit.
            var attempted = Math.Max(1, batch.Count);
            rows.RemoveRange(attempted, rows.Count - attempted);
            await SendAsync(sender, batch, rows, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            foreach (var row in rows)
            {
                row.Attempts++;
                row.LastError = exception.Message.Length > 2000 ? exception.Message[..2000] : exception.Message;
            }

            await db.SaveChangesAsync(CancellationToken.None);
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

    /// <summary>The module's unsent rows and the oldest one's age, at most every 15 seconds (metrics export every 60).</summary>
    private async Task MeasureBacklogAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        if (now - _backlogMeasuredAt < s_backlogInterval)
        {
            return;
        }

        _backlogMeasuredAt = now;
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TDbContext>();
        using (SuppressInstrumentationScope.Begin())
        {
            var unsent = db.Set<OutboxMessage>().Where(row => row.SentAt == null);
            var pending = await unsent.LongCountAsync(cancellationToken);
            var oldest = pending == 0 ? (DateTimeOffset?)null : await unsent.MinAsync(row => (DateTimeOffset?)row.OccurredAt, cancellationToken);
            s_backlog[module] = new Backlog(pending, oldest is { } at ? Math.Max(0, (now - at).TotalSeconds) : 0);
        }

        GC.KeepAlive(s_pending);
        GC.KeepAlive(s_oldestAge);
    }

    private sealed record Backlog(long Pending, double OldestAgeSeconds);

    private async Task SendAsync(ServiceBusSender sender, ServiceBusMessageBatch batch, List<OutboxMessage> rows, CancellationToken cancellationToken)
    {
        // A batch can contain many requests, so its span links to each row's trace.
        var links = rows.Select(row => ActivityContext.TryParse(row.TraceParent, null, out var context) ? new ActivityLink(context) : default)
            .Where(link => link.Context != default);
        using var activity = s_activitySource.StartActivity($"send {topic}", ActivityKind.Producer, parentContext: default, links: links);
        activity?.SetTag("messaging.destination.name", topic);
        activity?.SetTag("messaging.batch.message_count", rows.Count);

        try
        {
            if (batch.Count == 0)
            {
                await sender.SendMessageAsync(OutboxMessageMapping.ToServiceBusMessage(rows[0]), cancellationToken);
            }
            else
            {
                await sender.SendMessagesAsync(batch, cancellationToken);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            activity?.AddException(exception);
            throw;
        }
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
