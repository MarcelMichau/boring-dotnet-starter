using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.EntityFrameworkCore;
using Starter.SharedKernel;

namespace Starter.Messaging;

/// <summary>
/// Explicit registrations (no assembly scanning): event types with their source-generated JSON metadata, and the
/// handlers each consuming module registers per subject.
/// </summary>
public sealed class IntegrationEventRegistry
{
    private readonly Dictionary<Type, JsonTypeInfo> _jsonByType = [];
    private readonly Dictionary<string, JsonTypeInfo> _jsonBySubject = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Module, string Subject), HandlerRegistration> _handlers = [];

    public IReadOnlyCollection<HandlerRegistration> Handlers => _handlers.Values;

    internal void AddEvent<TEvent>(JsonTypeInfo<TEvent> jsonTypeInfo) where TEvent : IIntegrationEvent
    {
        _jsonByType[typeof(TEvent)] = jsonTypeInfo;
        _jsonBySubject[TEvent.Subject] = jsonTypeInfo;
    }

    internal void AddHandler(HandlerRegistration registration)
    {
        if (!_handlers.TryAdd((registration.Module, registration.Subject), registration))
        {
            throw new InvalidOperationException(
                $"Module '{registration.Module}' already has a handler for '{registration.Subject}'. Register one handler per subject and module.");
        }
    }

    internal JsonTypeInfo<TEvent> JsonFor<TEvent>() where TEvent : IIntegrationEvent =>
        _jsonByType.TryGetValue(typeof(TEvent), out var info)
            ? (JsonTypeInfo<TEvent>)info
            : throw new InvalidOperationException($"Integration event {typeof(TEvent).Name} is not registered. Call AddIntegrationEvent in its module.");

    internal JsonTypeInfo? JsonFor(string subject) => _jsonBySubject.GetValueOrDefault(subject);

    internal HandlerRegistration? HandlerFor(string module, string subject) => _handlers.GetValueOrDefault((module, subject));
}

/// <summary>One consuming module's handler for one subject.</summary>
/// <param name="Module">The consuming module (its subscription name), e.g. <c>orders</c>.</param>
/// <param name="Subject">The subject it handles.</param>
/// <param name="EventType">The contract type.</param>
/// <param name="HandlerName">The inbox's <c>Handler</c> value: <c>{module}.{subject}</c>, stable across handler renames.</param>
/// <param name="DbContextType">The consuming module's DbContext: handler work and inbox row commit together.</param>
/// <param name="Invoke">Resolves the handler from the message scope and calls it.</param>
public sealed record HandlerRegistration(
    string Module,
    string Subject,
    Type EventType,
    string HandlerName,
    Type DbContextType,
    Func<IServiceProvider, object, CancellationToken, Task<HandleResult>> Invoke);

/// <summary>Adds outbox rows to a module's DbContext; they commit with the business change.</summary>
public sealed class Outbox(IntegrationEventRegistry registry, ICurrentActor actor, TimeProvider clock)
{
    public void Add<TEvent>(DbContext db, TEvent integrationEvent) where TEvent : IIntegrationEvent
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(integrationEvent);

        var now = clock.GetUtcNow();
        db.Set<OutboxMessage>().Add(new OutboxMessage
        {
            Id = Guid.CreateVersion7(now),
            Type = TEvent.Subject,
            Payload = JsonSerializer.Serialize(integrationEvent, registry.JsonFor<TEvent>()),
            OrderingKey = integrationEvent.OrderingKey,
            InitiatedBy = actor.Actor.InitiatorId,
            OccurredAt = now,
            TraceParent = Activity.Current?.Id,
        });
    }
}
