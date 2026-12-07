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

internal sealed record FulfilOrder(Guid OrderId, string? InitiatedBy);

internal sealed class FulfilOrderOrchestration : TaskOrchestrator<FulfilOrder, string>
{
    private static readonly TaskOptions s_retry = TaskOptions.FromRetryPolicy(new RetryPolicy(
        maxNumberOfAttempts: 5, firstRetryInterval: TimeSpan.FromSeconds(2), backoffCoefficient: 2));

    public static string InstanceIdFor(Guid orderId) => $"fulfil-order-{orderId}";

    public override Task<string> RunAsync(TaskOrchestrationContext context, FulfilOrder input) =>
        context.CallActivityAsync<string>(nameof(ShipOrderActivity), input, s_retry);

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

internal sealed class StartFulfilmentWhenConfirmed(DurableTaskClient workflows, ICurrentActor actor) : IDomainEventHandler<OrderConfirmed>
{
    public Task HandleAsync(OrderConfirmed domainEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        return FulfilOrderOrchestration.StartAsync(
            workflows, new FulfilOrder(domainEvent.OrderId.Value, actor.Actor.OnBehalfOfId ?? actor.Actor.Id), cancellationToken);
    }
}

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
            ConflictError { Code: Order.NotConfirmedCode } notYet => throw new InvalidOperationException(notYet.Detail),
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
