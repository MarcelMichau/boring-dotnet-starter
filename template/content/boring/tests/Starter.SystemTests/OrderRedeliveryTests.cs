using System.Collections.Concurrent;
using System.Text.Json;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Azure.Messaging.ServiceBus;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Starter.Messaging;
using Starter.Modularity.Persistence;
using Starter.Orders.Contracts.IntegrationEvents;

namespace Starter.SystemTests;

[TestClass]
public sealed class OrderRedeliveryTests
{
    private static readonly HandlerScript s_script = new();

    public TestContext TestContext { get; set; } = null!;

    private CancellationToken Ct => TestContext.CancellationToken;

    [TestMethod]
    public async Task RetryLater_ThenHandled_IsRedeliveredAsScheduledCopiesAndHandledOnce()
    {
        var orderId = Guid.NewGuid();
        s_script.Plan(orderId, new RetryLater("not yet"), new RetryLater("still not"));

        await WithScriptedWorkerAsync(["00:00:01", "00:00:01", "00:00:01"], async client =>
        {
            var messageId = await SendAsync(client, orderId);

            await AppFixture.EventuallyAsync(async () => await InboxCountAsync(messageId) == 1, "the third attempt to be handled", Ct);
            Assert.AreEqual(3, s_script.Attempts(orderId));
            Assert.IsNull(await FindDeadLetterAsync(client, messageId));
        });
    }

    [TestMethod]
    public async Task RetryLater_EveryTime_DeadLettersAsRetriesExhausted_AndAReplayStartsTheScheduleAgain()
    {
        var orderId = Guid.NewGuid();
        s_script.Plan(orderId, new RetryLater("busy"), new RetryLater("busy"));

        await WithScriptedWorkerAsync(["00:00:01"], async client =>
        {
            var messageId = await SendAsync(client, orderId);

            ServiceBusReceivedMessage? deadLetter = null;
            await AppFixture.EventuallyAsync(async () => (deadLetter = await FindDeadLetterAsync(client, messageId)) is not null, "the dead letter", Ct);
            Assert.AreEqual(DeadLetterReasons.RetriesExhausted, deadLetter!.DeadLetterReason);
            Assert.AreEqual("busy", deadLetter.DeadLetterErrorDescription);
            Assert.AreEqual(2, s_script.Attempts(orderId), "The first delivery and one redelivery.");

            s_script.Plan(orderId, new RetryLater("one more time"));
            Assert.AreEqual(0, await AppFixture.RunJobAsync("dlq-replay", Ct));

            await AppFixture.EventuallyAsync(async () => await InboxCountAsync(messageId) == 1, "the replay to be handled", Ct);
            Assert.AreEqual(4, s_script.Attempts(orderId));
            Assert.IsNull(await FindDeadLetterAsync(client, messageId));
        });
    }

    private async Task WithScriptedWorkerAsync(string[] intervals, Func<ServiceBusClient, Task> test)
    {
        await RunWorkerCommandAsync(KnownResourceCommands.StopCommand);
        try
        {
            using var stopped = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            stopped.CancelAfter(TimeSpan.FromSeconds(30));
            await AppFixture.App.ResourceNotifications.WaitForResourceAsync(
                "worker", [KnownResourceStates.Exited, KnownResourceStates.Finished, KnownResourceStates.NotStarted], stopped.Token);

            var messaging = await AppFixture.App.GetConnectionStringAsync("messaging", Ct);
            var settings = new Dictionary<string, string?>
            {
                ["ConnectionStrings:messaging"] = messaging,
                [$"ConnectionStrings:{ModuleDatabase.ConnectionName}"] = await AppFixture.App.GetConnectionStringAsync("app-db", Ct),
            };
            for (var i = 0; i < intervals.Length; i++)
            {
                settings[$"Messaging:RedeliveryIntervals:{i}"] = intervals[i];
            }

            var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Testing", ApplicationName = "redelivery-tests" });
            builder.Configuration.AddInMemoryCollection(settings);
            builder.AddModuleDbContext<OrdersInboxDbContext>("orders");
            builder.AddServiceBusMessaging(new IntegrationEventRegistry(
            [
                new MessagingDescription("orders", [PublishedIntegrationEvent.For(OrdersIntegrationEventsJsonContext.Default.OrderPlacedV1)],
                    [new SubscriptionDescription("orders", "orders", [IntegrationEventConsumer.For<OrderPlacedV1, ScriptedHandler, OrdersInboxDbContext>()])]),
            ]));
            builder.Services.AddSingleton(s_script);
            using var host = builder.Build();
            await host.StartAsync(Ct);
            try
            {
                await using var client = new ServiceBusClient(messaging);
                await test(client);
            }
            finally
            {
                await host.StopAsync(CancellationToken.None);
            }
        }
        finally
        {
            await RunWorkerCommandAsync(KnownResourceCommands.StartCommand);
            using var running = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            running.CancelAfter(TimeSpan.FromSeconds(60));
            await AppFixture.App.ResourceNotifications.WaitForResourceAsync("worker", KnownResourceStates.Running, running.Token);
        }
    }

    private async Task<string> SendAsync(ServiceBusClient client, Guid orderId)
    {
        await using var sender = client.CreateSender("orders");
        var message = new ServiceBusMessage(BinaryData.FromString(JsonSerializer.Serialize(
            new OrderPlacedV1(orderId, "redelivery-test", 1m, TimeProvider.System.GetUtcNow()), OrdersIntegrationEventsJsonContext.Default.OrderPlacedV1)))
        {
            MessageId = Guid.NewGuid().ToString(),
            Subject = OrderPlacedV1.Subject,
            SessionId = orderId.ToString(),
            ContentType = "application/json",
        };
        message.ApplicationProperties[MessageProperties.InitiatedBy] = Guid.NewGuid().ToString();
        await sender.SendMessageAsync(message, Ct);
        return message.MessageId;
    }

    private async Task<ServiceBusReceivedMessage?> FindDeadLetterAsync(ServiceBusClient client, string messageId)
    {
        await using var deadLetters = client.CreateReceiver("orders", "orders", new ServiceBusReceiverOptions { SubQueue = SubQueue.DeadLetter });
        return (await deadLetters.PeekMessagesAsync(250, fromSequenceNumber: 0, Ct)).FirstOrDefault(message =>
            message.MessageId == messageId
            || (message.ApplicationProperties.TryGetValue(MessageProperties.OriginalMessageId, out var original) && (string)original == messageId));
    }

    private async Task RunWorkerCommandAsync(string command)
    {
        var result = await AppFixture.App.ResourceCommands.ExecuteCommandAsync("worker", command, Ct);
        Assert.IsTrue(result.Success, result.Message);
    }

    private async Task<int> InboxCountAsync(string messageId)
    {
        await using var connection = new SqlConnection(await AppFixture.App.GetConnectionStringAsync("app-db", Ct));
        await connection.OpenAsync(Ct);
        await using var command = new SqlCommand("SELECT COUNT(*) FROM orders.InboxMessages WHERE MessageId = @id", connection);
        command.Parameters.AddWithValue("id", messageId);
        return (int)(await command.ExecuteScalarAsync(Ct))!;
    }

    private sealed class OrdersInboxDbContext(DbContextOptions<OrdersInboxDbContext> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.HasDefaultSchema("orders").AddInbox();
    }

    private sealed class HandlerScript
    {
        private readonly ConcurrentDictionary<Guid, ConcurrentQueue<HandleResult>> _plans = new();
        private readonly ConcurrentDictionary<Guid, int> _attempts = new();

        public void Plan(Guid orderId, params HandleResult[] results) =>
            _plans.GetOrAdd(orderId, _ => new()).Enqueue(results);

        public int Attempts(Guid orderId) => _attempts.GetValueOrDefault(orderId);

        public HandleResult Next(Guid orderId)
        {
            _attempts.AddOrUpdate(orderId, 1, (_, count) => count + 1);
            return _plans.TryGetValue(orderId, out var plan) && plan.TryDequeue(out var result) ? result : new Handled();
        }
    }

    private sealed class ScriptedHandler(HandlerScript script) : IIntegrationEventHandler<OrderPlacedV1>
    {
        public Task<HandleResult> HandleAsync(OrderPlacedV1 integrationEvent, CancellationToken cancellationToken) =>
            Task.FromResult(script.Next(integrationEvent.OrderId));
    }
}

file static class QueueExtensions
{
    public static void Enqueue<T>(this ConcurrentQueue<T> queue, IEnumerable<T> items)
    {
        foreach (var item in items)
        {
            queue.Enqueue(item);
        }
    }
}
