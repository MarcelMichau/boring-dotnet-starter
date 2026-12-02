using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Starter.SharedKernel;

namespace Starter.Messaging;

/// <summary>
/// Subject → contract type → the consuming module's handler, inside one scope: sets the actor (this host on behalf of
/// <c>initiated-by</c>), checks the inbox, runs the handler and commits its change with the inbox row.
/// The Service Bus processors (phase 3) map the outcome to complete / abandon / dead-letter.
/// </summary>
public sealed class IntegrationEventDispatcher(
    IntegrationEventRegistry registry,
    IServiceScopeFactory scopes,
    IHostEnvironment environment,
    TimeProvider clock)
{
    public const string TelemetryName = "Starter.Messaging";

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
        var outcome = await DispatchCoreAsync(module, message, cancellationToken);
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
            new Actor(environment.ApplicationName, ActorType.Service, OnBehalfOfId: message.InitiatedBy));

        var db = (DbContext)services.GetRequiredService(registration.DbContextType);
        var key = message.InboxKey;
        if (await db.Set<InboxMessage>().AnyAsync(inbox => inbox.MessageId == key && inbox.Handler == registration.HandlerName, cancellationToken))
        {
            return new Duplicate();
        }

        switch (await registration.Invoke(services, integrationEvent, cancellationToken))
        {
            case Handled handled:
                db.Set<InboxMessage>().Add(new InboxMessage { MessageId = key, Handler = registration.HandlerName, ProcessedAt = clock.GetUtcNow() });
                try
                {
                    await db.SaveChangesAsync(cancellationToken);
                }
                catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2627 or 2601 })
                {
                    return new Duplicate(); // a concurrent delivery won the race: its change committed, ours rolled back
                }

                return handled;
            case RetryLater retry:
                return retry;
            case Poison poison:
                return poison;
        }

        throw new UnreachableException();
    }
}
