using DurableTask.Core.Exceptions;
using Microsoft.DurableTask;
using Microsoft.DurableTask.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Starter.Messaging;
using Starter.Modularity.Persistence;
using Starter.Orders.Domain;
using Starter.Orders.Domain.Events;
using Starter.Orders.Persistence;
using Starter.SharedKernel;

namespace Starter.Orders.Workflows;

/// <summary>The fulfilment workflow's input: the order, and who placed it (the audit's <c>OnBehalfOfId</c>).</summary>
internal sealed record FulfilOrder(Guid OrderId, string? InitiatedBy);

/// <summary>
/// The sample long workflow (design-messaging.md, "Long workflows"): a confirmed order is shipped. Started once per
/// order by <see cref="StartFulfilmentWhenConfirmed"/>. A real fulfilment would wait for
/// stock, a carrier booking or a person's approval here; durable timers and external events keep that state in the
/// Durable Task Scheduler, not in a database table.
/// </summary>
internal sealed class FulfilOrderOrchestration : TaskOrchestrator<FulfilOrder, string>
{
    /// <summary>
    /// The activity is retried: the workflow starts inside the transaction that confirms the order, before it commits,
    /// so the first attempt can find the order not yet confirmed.
    /// </summary>
    private static readonly TaskOptions s_retry = TaskOptions.FromRetryPolicy(new RetryPolicy(
        maxNumberOfAttempts: 5, firstRetryInterval: TimeSpan.FromSeconds(2), backoffCoefficient: 2));

    /// <summary>One instance per order. A redelivered message hits the same ID, and <see cref="StartAsync"/> refuses it.</summary>
    public static string InstanceIdFor(Guid orderId) => $"fulfil-order-{orderId}";

    public override Task<string> RunAsync(TaskOrchestrationContext context, FulfilOrder input) =>
        context.CallActivityAsync<string>(nameof(ShipOrderActivity), input, s_retry);

    /// <summary>
    /// Starts the workflow for an order unless it has run already. The deterministic ID alone isn't enough: without
    /// dedupe statuses a completed instance is started again (S13). Re-running a failed instance is a deliberate act
    /// (purge it, then redeliver), never a side effect of redelivery.
    /// </summary>
    public static async Task<bool> StartAsync(DurableTaskClient client, FulfilOrder input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(input);
        var options = new StartOrchestrationOptions(InstanceIdFor(input.OrderId)).WithDedupeStatuses(
            OrchestrationRuntimeStatus.Pending, OrchestrationRuntimeStatus.Running,
            OrchestrationRuntimeStatus.Completed, OrchestrationRuntimeStatus.Failed);
        try
        {
            await client.ScheduleNewOrchestrationInstanceAsync(nameof(FulfilOrderOrchestration), input, options, cancellationToken);
            return true;
        }
        catch (OrchestrationAlreadyExistsException)
        {
            return false;
        }
    }
}

/// <summary>
/// Starts the fulfilment workflow when the Worker confirms an order (<c>OrderPlacedConsumer</c>), inside the consumer's
/// SaveChanges. If that transaction then fails, the redelivered message confirms again and finds the workflow already
/// started; the workflow's activity retries until the confirmation is visible.
/// </summary>
internal sealed class StartFulfilmentWhenConfirmed(DurableTaskClient workflows, ICurrentActor actor) : IDomainEventHandler<OrderConfirmed>
{
    public Task HandleAsync(OrderConfirmed domainEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        return FulfilOrderOrchestration.StartAsync(
            workflows, new FulfilOrder(domainEvent.OrderId.Value, actor.Actor.OnBehalfOfId ?? actor.Actor.Id), cancellationToken);
    }
}

/// <summary>Ships the order as the Worker, on behalf of the person who placed it.</summary>
internal sealed partial class ShipOrderActivity(IServiceScopeFactory scopes, TimeProvider clock, ILogger<ShipOrderActivity> logger)
    : TaskActivity<FulfilOrder, string>
{
    public override async Task<string> RunAsync(TaskActivityContext context, FulfilOrder input)
    {
        ArgumentNullException.ThrowIfNull(input);
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<IActorContext>().Use(WorkerActor.OnBehalfOf(scope.ServiceProvider, input.InitiatedBy));
        var db = scope.ServiceProvider.GetRequiredService<OrdersDbContext>();

        var order = await db.Orders.SingleOrDefaultAsync(o => o.Id == new OrderId(input.OrderId));
        if (order is null)
        {
            return "missing";
        }

        return order.Ship(clock.GetUtcNow()) switch
        {
            OrderShipped => await SaveAsync(db),
            ConflictError { Code: Order.NotConfirmedCode } notYet => throw new InvalidOperationException(notYet.Detail),   // retried
            ConflictError conflict => NotShipped(input.OrderId, conflict),
        };
    }

    private static async Task<string> SaveAsync(OrdersDbContext db)
    {
        await db.SaveChangesAsync();
        return "shipped";
    }

    private string NotShipped(Guid orderId, ConflictError conflict)
    {
        LogNotShipped(logger, orderId, conflict.Code);
        return conflict.Code;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Order {OrderId} was not shipped: {Reason}")]
    private static partial void LogNotShipped(ILogger logger, Guid orderId, string reason);
}
