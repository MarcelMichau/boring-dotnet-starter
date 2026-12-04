using System.Net;
using System.Net.Http.Json;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Azure.Messaging.ServiceBus;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Starter.Messaging;
using Starter.Orders.Contracts;
using Starter.Orders.Contracts.IntegrationEvents;

namespace Starter.SystemTests;

/// <summary>
/// An order's integration event across processes: API → outbox → relay (Worker) → Service Bus emulator → processor
/// (Worker) → consumer → inbox (design-testing.md, layer 3).
/// </summary>
[TestClass]
public sealed partial class OrderMessagingTests
{
    public TestContext TestContext { get; set; } = null!;

    private CancellationToken Ct => TestContext.CancellationToken;

    [TestMethod]
    public async Task PlaceOrder_OrderPlacedV1_IsRelayedAndHandledByTheConsumer()
    {
        var orderId = await PlaceOrderAsync();
        var messageId = await OutboxMessageIdAsync(orderId);

        await AppFixture.EventuallyAsync(async () =>
            await InboxCountAsync(messageId) == 1 &&
            await ScalarAsync<DateTimeOffset?>("SELECT SentAt FROM orders.OutboxMessages WHERE Id = @id", ("id", Guid.Parse(messageId))) is not null,
            "the relay's send marker and the consumer's inbox row", Ct);

        // Confirmed by the consumer; the fulfilment workflow may already have shipped it (OrderWorkflowTests).
        var status = await ScalarAsync<string>("SELECT Status FROM orders.Orders WHERE Id = @id", ("id", orderId));
        Assert.IsTrue(status is "Confirmed" or "Shipped", $"Status was {status}.");
    }

    [TestMethod]
    public async Task OrderPlacedV1_DeliveredAgain_IsHandledOnce()
    {
        var orderId = await AssertReplayHandledOnceAsync("orders");
        Assert.AreEqual(1, await ScalarAsync<int>(
            "SELECT COUNT(*) FROM orders.AuditEntries WHERE EntityId = @id AND Action = 'orders.order.confirmed'", ("id", orderId.ToString())));
    }

    private async Task<Guid> AssertReplayHandledOnceAsync(string subscription)
    {
        var orderId = await PlaceOrderAsync();
        var messageId = await OutboxMessageIdAsync(orderId);
        await AppFixture.EventuallyAsync(async () => await InboxCountAsync(messageId, subscription) == 1, "the first delivery to be handled", Ct);

        // A second copy with a new MessageId (so topic duplicate detection lets it through) that carries the original
        // ID, as a dead-letter replay does: only the consumer's inbox can stop it.
        var payload = await ScalarAsync<string>("SELECT Payload FROM orders.OutboxMessages WHERE Id = @id", ("id", Guid.Parse(messageId)));
        await using var client = new ServiceBusClient(await AppFixture.App.GetConnectionStringAsync("messaging", Ct));
        await using var sender = client.CreateSender("orders");
        var copy = Replay(payload!, orderId, messageId, subscription);

        // Pause delivery so the test can prove the emulator routed this exact copy before the Worker sees it.
        await using var receiver = client.CreateReceiver("orders", subscription);
        await StopWorkerAsync();
        try
        {
            await sender.SendMessageAsync(copy, Ct);
            await AppFixture.EventuallyAsync(() => ContainsAsync(receiver, copy.MessageId), "the replay in the subscription", Ct);
        }
        finally
        {
            await RunWorkerCommandAsync(KnownResourceCommands.StartCommand);
        }

        await AppFixture.EventuallyAsync(async () => !await ContainsAsync(receiver, copy.MessageId), "the Worker to settle the replay", Ct);
        await using var deadLetters = client.CreateReceiver("orders", subscription, new ServiceBusReceiverOptions { SubQueue = SubQueue.DeadLetter });
        Assert.IsFalse(await ContainsAsync(deadLetters, copy.MessageId), "The Worker completed the duplicate.");

        Assert.AreEqual(0, await InboxCountAsync(copy.MessageId, subscription));
        Assert.AreEqual(1, await InboxCountAsync(messageId, subscription));
        return orderId;
    }

    [TestMethod]
    public async Task DeadLetteredMessage_ReplayedByTheJob_IsHandledOnceByItsSubscription()
    {
        // The Worker stays stopped until the replay is queued, so the relay can't send the order's own row first.
        await StopWorkerAsync();
        Guid orderId;
        string messageId;
        await using var client = new ServiceBusClient(await AppFixture.App.GetConnectionStringAsync("messaging", Ct));
        try
        {
            orderId = await PlaceOrderAsync();
            messageId = await OutboxMessageIdAsync(orderId);

            // What the relay would send, dead-lettered by hand as a consumer giving up on it would.
            await using var sender = client.CreateSender("orders");
            await sender.SendMessageAsync(await OutboxCopyAsync(messageId), Ct);
            await using var receiver = client.CreateReceiver("orders", "orders");
            var received = await ReceiveAsync(receiver, messageId);
            await receiver.DeadLetterMessageAsync(received, "test", "dead-lettered by the system test", Ct);

            Assert.AreEqual(0, await AppFixture.RunJobAsync("dlq-replay", Ct));
        }
        finally
        {
            await RunWorkerCommandAsync(KnownResourceCommands.StartCommand);
        }

        // The replay carries the original ID, so the consumer's inbox records it once, under the original.
        await AppFixture.EventuallyAsync(async () => await InboxCountAsync(messageId) == 1, "the Worker to handle the replay", Ct);
        await using var deadLetters = client.CreateReceiver("orders", "orders", new ServiceBusReceiverOptions { SubQueue = SubQueue.DeadLetter });
        Assert.IsFalse(await ContainsAsync(deadLetters, messageId), "The replay job completed the dead letter.");
        Assert.AreEqual(1, await ScalarAsync<int>(
            "SELECT COUNT(*) FROM orders.AuditEntries WHERE EntityId = @id AND Action = 'orders.order.confirmed'", ("id", orderId.ToString())));
    }

    private async Task StopWorkerAsync()
    {
        await RunWorkerCommandAsync(KnownResourceCommands.StopCommand);
        using var stopped = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        stopped.CancelAfter(TimeSpan.FromSeconds(30));
        await AppFixture.App.ResourceNotifications.WaitForResourceAsync(
            "worker", [KnownResourceStates.Exited, KnownResourceStates.Finished, KnownResourceStates.NotStarted], stopped.Token);
    }

    private async Task<ServiceBusMessage> OutboxCopyAsync(string messageId)
    {
        await using var connection = new SqlConnection(await AppFixture.App.GetConnectionStringAsync("app-db", Ct));
        await connection.OpenAsync(Ct);
        await using var command = new SqlCommand(
            "SELECT Type, Payload, OrderingKey, InitiatedBy, TraceParent FROM orders.OutboxMessages WHERE Id = @id", connection);
        command.Parameters.AddWithValue("id", Guid.Parse(messageId));
        await using var reader = await command.ExecuteReaderAsync(Ct);
        Assert.IsTrue(await reader.ReadAsync(Ct));
        return new OutboxMessage
        {
            Id = Guid.Parse(messageId),
            Type = reader.GetString(0),
            Payload = reader.GetString(1),
            OrderingKey = reader.GetString(2),
            InitiatedBy = reader.GetString(3),
            TraceParent = reader.IsDBNull(4) ? null : reader.GetString(4),
        }.ToServiceBusMessage();
    }

    private async Task<ServiceBusReceivedMessage> ReceiveAsync(ServiceBusReceiver receiver, string messageId)
    {
        while (true)
        {
            var message = await receiver.ReceiveMessageAsync(TimeSpan.FromSeconds(30), Ct)
                ?? throw new AssertFailedException($"Message {messageId} never reached the subscription.");
            if (message.MessageId == messageId)
            {
                return message;
            }

            await receiver.AbandonMessageAsync(message, cancellationToken: Ct);
        }
    }

    private async Task RunWorkerCommandAsync(string command)
    {
        var resource = AppFixture.App.Services.GetRequiredService<ResourceCommandService>();
        var result = await resource.ExecuteCommandAsync("worker", command, Ct);
        Assert.IsTrue(result.Success, result.Message);
    }

    private async Task<bool> ContainsAsync(ServiceBusReceiver receiver, string messageId) =>
        (await receiver.PeekMessagesAsync(100, fromSequenceNumber: 0, Ct)).Any(message => message.MessageId == messageId);

    private static ServiceBusMessage Replay(string payload, Guid orderId, string originalMessageId, string subscription)
    {
        var message = new ServiceBusMessage(BinaryData.FromString(payload))
        {
            MessageId = Guid.NewGuid().ToString(),
            Subject = OrderPlacedV1.Subject,
            SessionId = orderId.ToString(),
            ContentType = "application/json",
        };
        message.ApplicationProperties[MessageProperties.OriginalMessageId] = originalMessageId;
        message.ApplicationProperties[MessageProperties.ReplayTo] = subscription;
        message.ApplicationProperties[MessageProperties.InitiatedBy] = Guid.NewGuid().ToString();
        return message;
    }

    private async Task<Guid> PlaceOrderAsync()
    {
        using var client = AppFixture.UserClient(Guid.NewGuid().ToString(), OrdersPermissions.Write);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/orders")
        {
            Content = JsonContent.Create(new { customerReference = "system-test", deliveryAddress = "1 Test Street", lines = new[] { new { sku = "SKU-1", quantity = 1, unitPrice = 9.5m } } }),
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        using var response = await client.SendAsync(request, Ct);
        Assert.AreEqual(HttpStatusCode.Created, response.StatusCode, await response.Content.ReadAsStringAsync(Ct));
        var body = await response.Content.ReadFromJsonAsync<Created>(Ct);
        return body!.Id;
    }

    private async Task<string> OutboxMessageIdAsync(Guid orderId) =>
        (await ScalarAsync<Guid>("SELECT Id FROM orders.OutboxMessages WHERE OrderingKey = @key", ("key", orderId.ToString()))).ToString();

    private Task<int> InboxCountAsync(string messageId, string schema = "orders")
    {
        using var sql = new SqlCommandBuilder();
        return ScalarAsync<int>($"SELECT COUNT(*) FROM {sql.QuoteIdentifier(schema)}.InboxMessages WHERE MessageId = @id", ("id", messageId));
    }

    private async Task<T> ScalarAsync<T>(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new SqlConnection(await AppFixture.App.GetConnectionStringAsync("app-db", Ct));
        await connection.OpenAsync(Ct);
        await using var command = new SqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        var result = await command.ExecuteScalarAsync(Ct);
        return result is null or DBNull ? default! : (T)result;
    }

    private sealed record Created(Guid Id);
}
