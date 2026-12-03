using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Starter.SharedKernel;

namespace Starter.Messaging;

/// <summary>
/// Subject → contract type → the consuming module's handler, inside one scope: sets the actor (this host on behalf of
/// <c>initiated-by</c>), checks the inbox, runs the handler and commits its change with the inbox row.
/// <see cref="SubscriptionProcessors"/> map the outcome to complete / abandon / dead-letter.
/// </summary>
public sealed class IntegrationEventDispatcher(
    IntegrationEventRegistry registry,
    IServiceScopeFactory scopes,
    IHostEnvironment environment,
    IOptions<MessagingOptions> options,
    TimeProvider clock,
    ILogger<IntegrationEventDispatcher> logger)
{
    public const string TelemetryName = "Starter.Messaging";

    private const string InboxTable = "InboxMessages";

    private static readonly ActivitySource s_activitySource = new(TelemetryName);
    private static readonly Meter s_meter = new(TelemetryName);
    private static readonly Counter<long> s_handled = s_meter.CreateCounter<long>("starter.messaging.handled", description: "Messages handled, by outcome.");
    private static readonly Histogram<double> s_duration = s_meter.CreateHistogram<double>("starter.messaging.handle_duration", unit: "s");

    public async Task<DispatchOutcome> DispatchAsync(string module, IncomingMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        ActivityContext.TryParse(message.TraceParent, null, out var parent);
        using var activity = s_activitySource.StartActivity($"process {message.Subject}", ActivityKind.Consumer, parent);
        activity?.SetTag("messaging.message.id", message.MessageId);
        activity?.SetTag("enduser.id", message.InitiatedBy);

        var started = clock.GetTimestamp();
        DispatchOutcome outcome;
        // The initiator on every log line of the handling, as on the span (design-observability.md).
        using (logger.BeginScope<KeyValuePair<string, object?>[]>([new("enduser.id", message.InitiatedBy)]))
        {
            outcome = await DispatchCoreAsync(module, message, cancellationToken);
        }

        var outcomeName = outcome switch
        {
            Handled => "handled",
            Duplicate => "duplicate",
            RetryLater => "retry",
            Poison => "poison",
        };

        s_handled.Add(1, new TagList { { "module", module }, { "subject", message.Subject }, { "outcome", outcomeName } });
        s_duration.Record(clock.GetElapsedTime(started).TotalSeconds, new TagList { { "module", module }, { "subject", message.Subject } });
        activity?.SetTag("starter.messaging.outcome", outcomeName);
        return outcome;
    }

    /// <summary>This host's managed identity (object ID) in Azure; its application name locally and in tests.</summary>
    private string ActorId => string.IsNullOrWhiteSpace(options.Value.ActorId) ? environment.ApplicationName : options.Value.ActorId;

    private async Task<DispatchOutcome> DispatchCoreAsync(string module, IncomingMessage message, CancellationToken cancellationToken)
    {
        var registration = registry.HandlerFor(module, message.Subject);
        var json = registry.JsonFor(message.Subject);
        if (registration is null || json is null)
        {
            return new Poison($"Module '{module}' has no handler for subject '{message.Subject}'.");
        }

        object? integrationEvent;
        try
        {
            integrationEvent = JsonSerializer.Deserialize(message.Body.Span, json);
        }
        catch (JsonException exception)
        {
            return new Poison($"The body is not a valid {registration.EventType.Name}: {exception.Message}");
        }

        if (integrationEvent is null)
        {
            return new Poison($"The body is not a valid {registration.EventType.Name}.");
        }

        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        services.GetRequiredService<IActorContext>().Use(
            new Actor(ActorId, ActorType.Service, OnBehalfOfId: message.InitiatedBy));

        var db = (DbContext)services.GetRequiredService(registration.DbContextType);
        var key = message.InboxKey;
        if (await db.Set<InboxMessage>().AnyAsync(inbox => inbox.MessageId == key && inbox.Handler == registration.HandlerName, cancellationToken))
        {
            return new Duplicate();
        }

        return await registration.Invoke(services, integrationEvent, cancellationToken) switch
        {
            Handled handled => await CommitAsync(db, key, registration.HandlerName, handled, cancellationToken),
            RetryLater retry => retry,
            Poison poison => poison,
        };
    }

    /// <summary>The handler's change and the inbox row commit together, or neither does.</summary>
    private async Task<DispatchOutcome> CommitAsync(DbContext db, string key, string handlerName, Handled handled, CancellationToken cancellationToken)
    {
        db.Set<InboxMessage>().Add(new InboxMessage { MessageId = key, Handler = handlerName, ProcessedAt = clock.GetUtcNow() });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return handled;
        }
        catch (DbUpdateException exception) when (IsInboxKeyViolation(exception))
        {
            return new Duplicate(); // a concurrent delivery won the race: its change committed, ours rolled back
        }
        catch (DbUpdateConcurrencyException)
        {
            return new RetryLater("A concurrent change touched the same data; redeliver and handle it against the new state.");
        }
    }

    /// <summary>Only the inbox primary key means "already handled"; any other unique violation is the handler's own failure.</summary>
    private static bool IsInboxKeyViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2627 or 2601 } sql
        && sql.Message.Contains($"PK_{InboxTable}", StringComparison.Ordinal);
}
