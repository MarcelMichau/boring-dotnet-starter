using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Starter.Messaging;

namespace Starter.BuildingBlocks.Tests;

[TestClass]
public sealed class DeadLetterReplayTests
{
    private readonly FakeLogger<DeadLetterReplay> _logger = new();

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [DataRow(1, 1, 1)]
    [DataRow(250, 3, 2)]
    [DataRow(250, 3, 100)]
    public async Task Replay_MatchesBehindOtherSubjects_AreReplayedAndTheRestReleased(int others, int matches, int max)
    {
        var queue = new DeadLetterQueue([.. Enumerable.Repeat("orders.other.v1", others), .. Enumerable.Repeat("orders.order-placed.v1", matches)]);

        var replayed = await RunAsync(queue, new() { Subscription = "orders/billing", Subject = "orders.order-placed.v1", Max = max });

        var expected = Math.Min(matches, max);
        Assert.AreEqual(expected, replayed);
        Assert.HasCount(expected, queue.Sent);
        Assert.IsTrue(queue.Sent.All(copy => copy.Subject == "orders.order-placed.v1"));
        Assert.HasCount(others + matches - expected, queue.Available);
        Assert.IsEmpty(queue.Locked);
    }

    [TestMethod]
    public async Task Replay_NothingMatches_StopsWhenLocksExpireAndMessagesReturn()
    {
        var queue = new DeadLetterQueue([.. Enumerable.Repeat("orders.other.v1", 5)]) { LocksExpireAtOnce = true };

        var replayed = await RunAsync(queue, new() { Subscription = "orders/billing", Subject = "orders.order-placed.v1" });

        Assert.AreEqual(0, replayed);
        Assert.HasCount(5, queue.Available);
    }

    [TestMethod]
    public async Task Replay_OtherMessagesReturnDuringALongRun_StillReplaysEveryMatch()
    {
        var queue = new DeadLetterQueue([.. Enumerable.Repeat("orders.other.v1", 5), .. Enumerable.Repeat("orders.order-placed.v1", 10)])
        {
            LocksExpireOnReceive = true,
            BatchLimit = 6,
        };

        var replayed = await RunAsync(queue, new() { Subscription = "orders/billing", Subject = "orders.order-placed.v1" });

        Assert.AreEqual(10, replayed);
        Assert.HasCount(5, queue.Available);
    }

    [TestMethod]
    public async Task Replay_ReleaseFails_ReturnsAndLogsTheResult()
    {
        var queue = new DeadLetterQueue(["orders.other.v1", "orders.order-placed.v1"]) { ReleaseFails = true };

        var replayed = await RunAsync(queue, new() { Subscription = "orders/billing", Subject = "orders.order-placed.v1" });

        Assert.AreEqual(1, replayed);
        AssertLogged(LogLevel.Information, "replayed 1 message(s)");
        AssertLogged(LogLevel.Warning, "Could not release");
    }

    [TestMethod]
    public async Task Replay_SendFails_LogsWhatWasReplayedAndSurfacesTheFailure()
    {
        var queue = new DeadLetterQueue(["orders.other.v1", "orders.order-placed.v1", "orders.order-placed.v1"]) { ReleaseFails = true, SendLimit = 1 };

        var failure = await Assert.ThrowsExactlyAsync<ServiceBusException>(
            () => RunAsync(queue, new() { Subscription = "orders/billing", Subject = "orders.order-placed.v1" }));

        Assert.AreEqual(ServiceBusFailureReason.QuotaExceeded, failure.Reason);
        AssertLogged(LogLevel.Information, "replayed 1 message(s)");
    }

    private void AssertLogged(LogLevel level, string text) =>
        Assert.IsTrue(_logger.Collector.GetSnapshot().Any(entry => entry.Level == level && entry.Message.Contains(text, StringComparison.Ordinal)));

    private Task<int> RunAsync(DeadLetterQueue queue, DeadLetterReplayOptions options) =>
        new DeadLetterReplay(new FakeClient(queue), Options.Create(options), _logger).RunAsync(TestContext.CancellationToken);

    private sealed class DeadLetterQueue
    {
        public DeadLetterQueue(IReadOnlyList<string> subjects)
        {
            for (var i = 0; i < subjects.Count; i++)
            {
                Available.Add(i + 1, ServiceBusModelFactory.ServiceBusReceivedMessage(
                    BinaryData.FromString("{}"), messageId: $"message-{i + 1}", subject: subjects[i], sequenceNumber: i + 1));
            }
        }

        public bool LocksExpireAtOnce { get; init; }

        public bool LocksExpireOnReceive { get; init; }

        public int BatchLimit { get; init; } = int.MaxValue;

        public int SendLimit { get; init; } = int.MaxValue;

        public bool ReleaseFails { get; init; }

        public SortedDictionary<long, ServiceBusReceivedMessage> Available { get; } = [];

        public Dictionary<long, ServiceBusReceivedMessage> Locked { get; } = [];

        public List<ServiceBusMessage> Sent { get; } = [];

        public List<ServiceBusReceivedMessage> Receive(int count)
        {
            if (LocksExpireOnReceive)
            {
                foreach (var (number, message) in Locked)
                {
                    Available.Add(number, message);
                }

                Locked.Clear();
            }

            var batch = Available.Values.Take(Math.Min(count, BatchLimit)).ToList();
            foreach (var message in batch.Where(_ => !LocksExpireAtOnce))
            {
                Available.Remove(message.SequenceNumber);
                Locked.Add(message.SequenceNumber, message);
            }

            return batch;
        }

        public void Settle(ServiceBusReceivedMessage message, bool release)
        {
            if (release && ReleaseFails)
            {
                throw new ServiceBusException("The connection failed.", ServiceBusFailureReason.ServiceCommunicationProblem);
            }

            if (!Locked.Remove(message.SequenceNumber))
            {
                throw new ServiceBusException("The lock expired.", ServiceBusFailureReason.MessageLockLost);
            }

            if (release)
            {
                Available.Add(message.SequenceNumber, message);
            }
        }
    }

    private sealed class FakeClient(DeadLetterQueue queue) : ServiceBusClient
    {
        public override ServiceBusReceiver CreateReceiver(string topicName, string subscriptionName, ServiceBusReceiverOptions options) => new FakeReceiver(queue);

        public override ServiceBusSender CreateSender(string queueOrTopicName) => new FakeSender(queue);
    }

    private sealed class FakeSender(DeadLetterQueue queue) : ServiceBusSender
    {
        public override Task SendMessageAsync(ServiceBusMessage message, CancellationToken cancellationToken = default)
        {
            if (queue.Sent.Count >= queue.SendLimit)
            {
                throw new ServiceBusException("The topic is full.", ServiceBusFailureReason.QuotaExceeded);
            }

            queue.Sent.Add(message);
            return Task.CompletedTask;
        }

        public override Task CloseAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class FakeReceiver(DeadLetterQueue queue) : ServiceBusReceiver
    {
        public override Task<IReadOnlyList<ServiceBusReceivedMessage>> ReceiveMessagesAsync(
            int maxMessages, TimeSpan? maxWaitTime = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ServiceBusReceivedMessage>>(queue.Receive(maxMessages));

        public override Task CompleteMessageAsync(ServiceBusReceivedMessage message, CancellationToken cancellationToken = default)
        {
            queue.Settle(message, release: false);
            return Task.CompletedTask;
        }

        public override Task AbandonMessageAsync(
            ServiceBusReceivedMessage message, IDictionary<string, object>? propertiesToModify = null, CancellationToken cancellationToken = default)
        {
            queue.Settle(message, release: true);
            return Task.CompletedTask;
        }

        public override Task CloseAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
