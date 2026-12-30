using Azure.Messaging.ServiceBus;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Starter.Messaging;
using Starter.Orders.Contracts.IntegrationEvents;
using Starter.Orders.Persistence;
using Starter.SharedKernel;
using Starter.Testing;

namespace Starter.Orders.IntegrationTests;

[TestClass]
public sealed class OutboxRelayTests
{
    private static IHost? s_worker;
    private static string s_connectionString = null!;

    public TestContext TestContext { get; set; } = null!;

    private static IHost Worker => s_worker ?? throw new InvalidOperationException("The test worker has not been initialized.");

    private CancellationToken Ct => TestContext.CancellationToken;

    [ClassInitialize]
    public static async Task CreateDatabaseAsync(TestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        s_connectionString = new SqlConnectionStringBuilder(OrdersApi.Sql.ConnectionString) { InitialCatalog = $"relay-{Guid.NewGuid():N}" }.ConnectionString;

        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = ApiFactory.TestingEnvironment });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { [$"ConnectionStrings:{SqlServerFixture.DatabaseName}"] = s_connectionString });
        var orders = new OrdersModule();
        builder.Services.AddOutboxMessaging(new IntegrationEventRegistry([orders.Messaging]));
        orders.AddWorker(builder);
        var worker = builder.Build();
        s_worker = worker;

        await using var scope = worker.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<OrdersDbContext>().Database.MigrateAsync(context.CancellationToken);
    }

    [ClassCleanup]
    public static void DisposeWorker() => s_worker?.Dispose();

    [TestMethod]
    public async Task RelayBatch_UnsentRows_SendsThemInCommitOrderWhateverTheirClocksSay()
    {
        var at = TimeProvider.System.GetUtcNow();
        var first = Row(at.AddSeconds(5));
        var second = Row(at);
        var third = Row(at.AddSeconds(-5));
        await AddAsync(first);
        await AddAsync(second);
        await AddAsync(third);
        var sender = new RecordingSender(batchCapacity: 1);

        var sent = await RelayUntilSentAsync(sender, first.Id, second.Id, third.Id);

        CollectionAssert.AreEqual(
            new[] { first.Id.ToString(), second.Id.ToString(), third.Id.ToString() },
            sent.Select(m => m.MessageId).Where(new[] { first.Id.ToString(), second.Id.ToString(), third.Id.ToString() }.Contains).ToArray(),
            "SequenceNumber (commit) order, not OccurredAt");
        await using var scope = Worker.Services.CreateAsyncScope();
        var rows = await scope.ServiceProvider.GetRequiredService<OrdersDbContext>().OutboxMessages.AsNoTracking()
            .Where(r => r.Id == first.Id || r.Id == second.Id || r.Id == third.Id).ToListAsync(Ct);
        Assert.IsTrue(rows.All(r => r.SentAt is not null && r.Attempts == 1 && r.LastError is null));
    }

    [TestMethod]
    public async Task OutboxAdd_SeveralEventsInOneTransaction_NumbersThemInTheOrderTheyWereAdded()
    {
        await using var scope = Worker.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<IActorContext>().Use(new Actor("relay-test", ActorType.System));
        var db = scope.ServiceProvider.GetRequiredService<OrdersDbContext>();
        var outbox = scope.ServiceProvider.GetRequiredService<Outbox>();
        var events = Enumerable.Range(1, 5).Select(i => new OrderPlacedV1(Guid.NewGuid(), $"CUST-{i}", i, TimeProvider.System.GetUtcNow())).ToArray();

        foreach (var integrationEvent in events)
        {
            await outbox.AddAsync(db, integrationEvent, Ct);
        }

        await db.SaveChangesAsync(Ct);

        var keys = events.Select(e => e.OrderingKey).ToArray();
        var stored = await db.OutboxMessages.AsNoTracking().Where(r => keys.Contains(r.OrderingKey))
            .OrderBy(r => r.SequenceNumber).Select(r => r.OrderingKey).ToListAsync(Ct);
        CollectionAssert.AreEqual(keys, stored);
        var ids = await db.OutboxMessages.AsNoTracking().Where(r => keys.Contains(r.OrderingKey)).Select(r => r.Id).ToArrayAsync(Ct);
        await RelayUntilSentAsync(new RecordingSender(), ids);
    }

    [TestMethod]
    public async Task OutboxAdd_AlternatingReplicas_NumbersThemInTheOrderTheyWereAdded()
    {
        await using var firstReplica = Replica();
        await using var secondReplica = Replica();
        var rows = new List<OutboxMessage>();

        foreach (var replica in new[] { firstReplica, secondReplica, firstReplica, secondReplica })
        {
            var row = Row(TimeProvider.System.GetUtcNow());
            await replica.OutboxMessages.AddAsync(row, Ct);
            rows.Add(row);
        }

        var numbers = rows.Select(row => row.SequenceNumber).ToArray();
        CollectionAssert.AreEqual(numbers.Order().ToArray(), numbers, "A replica must not reserve a block of sequence numbers.");

        static OrdersDbContext Replica() => new(new DbContextOptionsBuilder<OrdersDbContext>()
            .UseSqlServer(s_connectionString).EnableServiceProviderCaching(false).Options);
    }

    [TestMethod]
    public async Task RelayBatch_Row_CarriesThePlainServiceBusProperties()
    {
        const string TraceParent = "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01";
        var row = Row(TimeProvider.System.GetUtcNow(), traceParent: TraceParent);
        await AddAsync(row);
        var sender = new RecordingSender();

        var message = (await RelayUntilSentAsync(sender, row.Id)).Single(m => m.MessageId == row.Id.ToString());

        Assert.AreEqual(row.Type, message.Subject);
        Assert.AreEqual(row.OrderingKey, message.SessionId);
        Assert.AreEqual("application/json", message.ContentType);
        Assert.AreEqual("4bf92f3577b34da6a3ce929d0e0e4736", message.CorrelationId);
        Assert.AreEqual(row.InitiatedBy, message.ApplicationProperties[MessageProperties.InitiatedBy]);
        Assert.AreEqual(TraceParent, message.ApplicationProperties[MessageProperties.TraceParent]);
        Assert.AreEqual(row.Payload, message.Body.ToString());
    }

    [TestMethod]
    public async Task RelayBatch_SendFails_LeavesRowsUnsentWithTheError()
    {
        var row = Row(TimeProvider.System.GetUtcNow());
        await AddAsync(row);
        var relay = Relay();

        var failure = await Assert.ThrowsAsync<ServiceBusException>(() => relay.RelayBatchAsync(new RecordingSender(fail: true), Ct));

        await using var scope = Worker.Services.CreateAsyncScope();
        var stored = await scope.ServiceProvider.GetRequiredService<OrdersDbContext>().OutboxMessages.AsNoTracking().SingleAsync(r => r.Id == row.Id, Ct);
        Assert.IsNull(stored.SentAt);
        Assert.AreEqual(1, stored.Attempts);
        Assert.AreEqual(failure.Message, stored.LastError);
        await RelayUntilSentAsync(new RecordingSender(), row.Id);
    }

    [TestMethod]
    public async Task Relay_SendsFailing_BacksOffDoublingWhileKeepingTheLock()
    {
        var clock = new TimerCountingClock(TimeProvider.System.GetUtcNow());
        var row = Row(clock.GetUtcNow());
        await AddAsync(row);
        var sender = new RecordingSender(failures: 3);
        var module = new OrdersModule().Name;
        var relay = new OutboxRelay<OrdersDbContext>(
            module, module, new SenderClient(sender), Worker.Services.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new MessagingOptions { RelayPollInterval = TimeSpan.FromSeconds(1), RelayLockWait = TimeSpan.FromSeconds(1) }),
            clock, NullLogger<OutboxRelay<OrdersDbContext>>.Instance);

        await relay.StartAsync(Ct);
        try
        {
            await WaitUntilAsync(() => sender.Attempts == 1);
            Assert.IsNull(await OutboxLock.TryAcquireAsync(s_connectionString, module, TimeSpan.FromSeconds(1), Ct), "The relay keeps its lock while it backs off.");

            foreach (var (delay, attempt) in new[] { (TimeSpan.FromSeconds(1), 2), (TimeSpan.FromSeconds(2), 3), (TimeSpan.FromSeconds(4), 4) })
            {
                await WaitUntilAsync(() => clock.Timers == attempt - 1);
                clock.Advance(delay - TimeSpan.FromMilliseconds(1));
                await Task.Delay(200, Ct);
                Assert.AreEqual(attempt - 1, sender.Attempts, $"No retry before {delay}.");
                clock.Advance(TimeSpan.FromMilliseconds(1));
                await WaitUntilAsync(() => sender.Attempts == attempt);
            }

            await WaitUntilAsync(() => sender.Sent.Any(m => m.MessageId == row.Id.ToString()));
        }
        finally
        {
            await relay.StopAsync(CancellationToken.None);
        }
    }

    [TestMethod]
    public async Task OutboxLock_HeldByOneRelay_IsNotGrantedToAnotherUntilReleased()
    {
        var module = $"probe-{Guid.NewGuid():N}";

        await using (var first = await OutboxLock.TryAcquireAsync(s_connectionString, module, TimeSpan.FromSeconds(1), Ct))
        {
            Assert.IsNotNull(first);
            Assert.IsTrue(await first.IsHeldAsync(Ct));
            Assert.IsNull(await OutboxLock.TryAcquireAsync(s_connectionString, module, TimeSpan.FromSeconds(1), Ct));
        }

        await using var second = await OutboxLock.TryAcquireAsync(s_connectionString, module, TimeSpan.FromSeconds(1), Ct);
        Assert.IsNotNull(second, "Closing the holder's connection releases the lock.");
    }

    private static OutboxRelay<OrdersDbContext> Relay() => new(
        new OrdersModule().Name,
        new OrdersModule().Name,
        new UnusedClient(),
        Worker.Services.GetRequiredService<IServiceScopeFactory>(),
        Options.Create(new MessagingOptions { RelayBatchSize = 50 }),
        TimeProvider.System,
        NullLogger<OutboxRelay<OrdersDbContext>>.Instance);

    private async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var waited = 0; waited < 200 && !condition(); waited++)
        {
            await Task.Delay(50, Ct);
        }

        Assert.IsTrue(condition(), "Timed out waiting for the relay.");
    }

    /// <summary>Tests share the database, so relay batches until this test's rows are out; returns everything sent.</summary>
    private async Task<IReadOnlyList<ServiceBusMessage>> RelayUntilSentAsync(RecordingSender sender, params Guid[] ids)
    {
        var relay = Relay();
        var wanted = ids.Select(id => id.ToString()).ToHashSet();
        for (var attempt = 0; attempt < 100 && !wanted.IsSubsetOf(sender.Sent.Select(m => m.MessageId)); attempt++)
        {
            await relay.RelayBatchAsync(sender, Ct);
        }

        Assert.IsTrue(wanted.IsSubsetOf(sender.Sent.Select(m => m.MessageId)), "The relay never sent the rows.");
        return sender.Sent;
    }

    private async Task AddAsync(params OutboxMessage[] rows)
    {
        await using var scope = Worker.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrdersDbContext>();
        await db.OutboxMessages.AddRangeAsync(rows, Ct);
        await db.SaveChangesAsync(Ct);
    }

    private static OutboxMessage Row(DateTimeOffset occurredAt, string? traceParent = null) => new()
    {
        Id = Guid.CreateVersion7(occurredAt),
        Type = "orders.order-placed.v1",
        Payload = """{"orderId":"8b0d3a4e-1f0a-4b8e-9e1e-2f4a3c5d6e7f"}""",
        OrderingKey = Guid.NewGuid().ToString(),
        InitiatedBy = ApiFactory.NewObjectId(),
        OccurredAt = occurredAt,
        TraceParent = traceParent,
    };

    private sealed class RecordingSender(bool fail = false, int batchCapacity = int.MaxValue, int failures = 0) : ServiceBusSender
    {
        private readonly List<ServiceBusMessage> _sent = [];
        private readonly List<ServiceBusMessage> _batch = [];
        private int _attempts;

        public IReadOnlyList<ServiceBusMessage> Sent => _sent;

        public int Attempts => Volatile.Read(ref _attempts);

        public override ValueTask<ServiceBusMessageBatch> CreateMessageBatchAsync(CancellationToken cancellationToken = default)
        {
            _batch.Clear();
            return ValueTask.FromResult(ServiceBusModelFactory.ServiceBusMessageBatch(
                batchSizeBytes: 0, batchMessageStore: _batch, batchOptions: new(), tryAddCallback: _ => _batch.Count < batchCapacity));
        }

        public override Task SendMessagesAsync(ServiceBusMessageBatch messageBatch, CancellationToken cancellationToken = default)
        {
            var attempt = Interlocked.Increment(ref _attempts);
            if (fail || attempt <= failures)
            {
                throw new ServiceBusException("The namespace is unreachable.", ServiceBusFailureReason.ServiceCommunicationProblem);
            }

            _sent.AddRange(_batch);
            return Task.CompletedTask;
        }
    }

    private sealed class SenderClient(ServiceBusSender sender) : ServiceBusClient
    {
        public override ServiceBusSender CreateSender(string queueOrTopicName) => sender;
    }

    /// <summary>The relay's client is only used by its background loop, which these tests don't start.</summary>
    private sealed class UnusedClient : ServiceBusClient;
}

internal sealed class TimerCountingClock(DateTimeOffset start) : FakeTimeProvider(start)
{
    private int _timers;

    public int Timers => Volatile.Read(ref _timers);

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        Interlocked.Increment(ref _timers);
        return base.CreateTimer(callback, state, dueTime, period);
    }
}
