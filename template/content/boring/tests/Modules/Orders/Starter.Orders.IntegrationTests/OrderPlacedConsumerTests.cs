using System.Net.Http.Json;
using System.Text;
//#if (workflows)
using Microsoft.DurableTask.Client;
//#endif
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Starter.Messaging;
using Starter.Orders.Contracts;
using Starter.Orders.Contracts.IntegrationEvents;
using Starter.Orders.Domain;
//#if (workflows)
using Starter.Orders.Workflows;
//#endif
using Starter.Testing;

namespace Starter.Orders.IntegrationTests;

[TestClass]
public sealed class OrderPlacedConsumerTests
{
    private static IHost s_worker = null!;
    //#if (workflows)
    private static readonly RecordingWorkflowClient s_workflows = new();
    //#endif

    public TestContext TestContext { get; set; } = null!;

    private CancellationToken Ct => TestContext.CancellationToken;

    [ClassInitialize]
    public static void StartWorker(TestContext context)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = ApiFactory.TestingEnvironment });
        builder.Configuration.AddInMemoryCollection(OrdersApi.Sql.Settings);
        var orders = new OrdersModule();
        builder.Services.AddIntegrationEventDispatch(new IntegrationEventRegistry([orders.Messaging]));
        orders.AddWorker(builder);
        builder.Logging.AddFakeLogging().AddFilter<FakeLoggerProvider>(null, LogLevel.Information);
        //#if (workflows)
        builder.Services.AddSingleton<DurableTaskClient>(s_workflows);
        //#endif
        s_worker = builder.Build();
    }

    [ClassCleanup]
    public static void StopWorker() => s_worker.Dispose();

    [TestMethod]
    public async Task OrderPlacedV1_ForAPlacedOrder_ConfirmsItOnBehalfOfTheCaller()
    {
        var caller = ApiFactory.NewObjectId();
        var orderId = await PlaceOrderAsync(caller);
        var message = await OutboxMessageAsync(orderId);

        var outcome = await DispatchAsync(message);

        Assert.IsInstanceOfType<Handled>(outcome.Value);
        var order = await OrdersApi.QueryAsync(db => db.Orders.AsNoTracking().SingleAsync(o => o.Id == new OrderId(orderId), Ct));
        Assert.AreEqual(OrderStatus.Confirmed, order.Status);
        var audit = await OrdersApi.QueryAsync(db => db.AuditEntries.SingleAsync(a => a.EntityId == orderId.ToString() && a.Action == "orders.order.confirmed", Ct));
        Assert.AreEqual("service", audit.ActorType);
        Assert.AreEqual(caller, audit.OnBehalfOfId);
        Assert.IsTrue(await InboxHasAsync(message.MessageId));
        //#if (workflows)

        var started = s_workflows.Started[FulfilOrderOrchestration.InstanceIdFor(orderId)];
        Assert.AreEqual(nameof(FulfilOrderOrchestration), started.Name.Name);
        Assert.AreEqual(new FulfilOrder(orderId, caller), started.Input);
        //#endif
    }

    [TestMethod]
    public async Task OrderPlacedV1_DeliveredTwice_IsHandledOnce()
    {
        var orderId = await PlaceOrderAsync(ApiFactory.NewObjectId());
        var message = await OutboxMessageAsync(orderId);

        var first = await DispatchAsync(message);
        var second = await DispatchAsync(message);

        Assert.IsInstanceOfType<Handled>(first.Value);
        Assert.IsInstanceOfType<Duplicate>(second.Value);
        Assert.AreEqual(1, await OrdersApi.QueryAsync(db => db.AuditEntries.CountAsync(a => a.EntityId == orderId.ToString() && a.Action == "orders.order.confirmed", Ct)));
    }

    [TestMethod]
    public async Task OrderPlacedV1_Replayed_UsesTheOriginalMessageIdForTheInbox()
    {
        var orderId = await PlaceOrderAsync(ApiFactory.NewObjectId());
        var message = await OutboxMessageAsync(orderId);
        await DispatchAsync(message);

        var replay = await DispatchAsync(message with { MessageId = Guid.NewGuid().ToString(), OriginalMessageId = message.MessageId });

        Assert.IsInstanceOfType<Duplicate>(replay.Value);
    }

    [TestMethod]
    public async Task Message_UnknownSubject_IsPoison()
    {
        var outcome = await DispatchAsync(new IncomingMessage(Guid.NewGuid().ToString(), "orders.something-else.v1", "{}"u8.ToArray(), "someone"));

        Assert.IsInstanceOfType<Poison>(outcome.Value);
    }

    [TestMethod]
    public async Task Message_BodyIsNotTheContract_IsPoison()
    {
        var outcome = await DispatchAsync(new IncomingMessage(Guid.NewGuid().ToString(), OrderPlacedV1.Subject, "not json"u8.ToArray(), "someone"));

        Assert.IsInstanceOfType<Poison>(outcome.Value);
    }

    [TestMethod]
    public async Task OrderPlacedV1_HandlerLogs_CarryTheInitiatorAsEnduserId()
    {
        var caller = ApiFactory.NewObjectId();
        var orderId = await PlaceOrderAsync(caller);
        var message = await OutboxMessageAsync(orderId);
        await DispatchAsync(message);

        // A second copy under a new ID: the order is already confirmed, so the consumer logs why it did nothing.
        var second = await DispatchAsync(message with { MessageId = Guid.NewGuid().ToString() });
        Assert.IsInstanceOfType<Handled>(second.Value);

        var log = s_worker.Services.GetRequiredService<FakeLogCollector>().GetSnapshot()
            .Single(record => record.Message.Contains(orderId.ToString(), StringComparison.Ordinal) && record.Message.Contains("not confirmed", StringComparison.Ordinal));
        var scope = log.Scopes.OfType<IEnumerable<KeyValuePair<string, object?>>>().SelectMany(pairs => pairs).ToList();
        CollectionAssert.Contains(scope, new KeyValuePair<string, object?>("enduser.id", caller));
    }

    private Task<DispatchOutcome> DispatchAsync(IncomingMessage message) =>
        s_worker.Services.GetRequiredService<IntegrationEventDispatcher>().DispatchAsync(new OrdersModule().Name, message, Ct);

    private async Task<Guid> PlaceOrderAsync(string caller)
    {
        using var client = OrdersApi.Api.CreateUserClientAs(caller, OrdersPermissions.Write);
        using var response = await client.PlaceAsync(ct: Ct);
        return (await response.Content.ReadFromJsonAsync<OrderDto>(Ct))!.Id;
    }

    private async Task<IncomingMessage> OutboxMessageAsync(Guid orderId)
    {
        var row = await OrdersApi.QueryAsync(db => db.OutboxMessages.SingleAsync(m => m.OrderingKey == orderId.ToString(), Ct));
        return new IncomingMessage(row.Id.ToString(), row.Type, Encoding.UTF8.GetBytes(row.Payload), row.InitiatedBy, TraceParent: row.TraceParent);
    }

    private Task<bool> InboxHasAsync(string messageId) =>
        OrdersApi.QueryAsync(db => db.Set<InboxMessage>().AnyAsync(m => m.MessageId == messageId, Ct));
}
