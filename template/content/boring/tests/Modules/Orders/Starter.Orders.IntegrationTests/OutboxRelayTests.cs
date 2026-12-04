using Azure.Messaging.ServiceBus;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Starter.Messaging;
using Starter.Orders.Persistence;
using Starter.Testing;

namespace Starter.Orders.IntegrationTests;

/// <summary>
/// The outbox relay against real SQL Server with a hand-written <see cref="ServiceBusSender"/> fake: write order,
/// message properties, failure handling and the single-active-relay lock. Its own database on the shared container,
/// because a relay sends every unsent row and other tests assert their rows stay unsent.
/// </summary>
[TestClass]
public sealed class OutboxRelayTests
{
    private static IHost s_worker = null!;
    private static string s_connectionString = null!;

    public TestContext TestContext { get; set; } = null!;

    private CancellationToken Ct => TestContext.CancellationToken;

    [ClassInitialize]
    public static async Task CreateDatabaseAsync(TestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        s_connectionString = new SqlConnectionStringBuilder(OrdersApi.Sql.ConnectionString) { InitialCatalog = $"relay-{Guid.NewGuid():N}" }.ConnectionString;

        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = ApiFactory.TestingEnvironment });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { [$"ConnectionStrings:{SqlServerFixture.DatabaseName}"] = s_connectionString });
        new OrdersModule().AddWorker(builder);
        s_worker = builder.Build();

        await using var scope = s_worker.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<OrdersDbContext>().Database.MigrateAsync(context.CancellationToken);
    }

    [ClassCleanup]
    public static void DisposeWorker() => s_worker?.Dispose();

    [TestMethod]
    public async Task RelayBatch_UnsentRows_SendsThemInWriteOrderAndMarksThemSent()
    {
        var at = TimeProvider.System.GetUtcNow();
        var later = Row(at.AddMilliseconds(5));
        var sameTimeB = Row(at, id: new Guid("00000000-0000-7000-8000-00000000000b"));
        var sameTimeA = Row(at, id: new Guid("00000000-0000-7000-8000-00000000000a"));
        await AddAsync(later, sameTimeB, sameTimeA);
        var sender = new RecordingSender(batchCapacity: 1);

        var sent = await RelayUntilSentAsync(sender, later.Id, sameTimeB.Id, sameTimeA.Id);

        CollectionAssert.AreEqual(
            new[] { sameTimeA.Id.ToString(), sameTimeB.Id.ToString(), later.Id.ToString() },
            sent.Where(m => m.MessageId == later.Id.ToString() || m.MessageId == sameTimeA.Id.ToString() || m.MessageId == sameTimeB.Id.ToString()).Select(m => m.MessageId).ToArray(),
            "OccurredAt order, then Id as the tiebreak");
        await using var scope = s_worker.Services.CreateAsyncScope();
        var rows = await scope.ServiceProvider.GetRequiredService<OrdersDbContext>().OutboxMessages.AsNoTracking()
            .Where(r => r.Id == later.Id || r.Id == sameTimeA.Id || r.Id == sameTimeB.Id).ToListAsync(Ct);
        Assert.IsTrue(rows.All(r => r.SentAt is not null && r.Attempts == 1 && r.LastError is null));
    }

    [TestMethod]
    public async Task RelayBatch_Row_CarriesThePlainServiceBusProperties()
    {
        const string traceParent = "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01";
        var row = Row(TimeProvider.System.GetUtcNow(), traceParent: traceParent);
        await AddAsync(row);
        var sender = new RecordingSender();

        var message = (await RelayUntilSentAsync(sender, row.Id)).Single(m => m.MessageId == row.Id.ToString());

        Assert.AreEqual(row.Type, message.Subject);
        Assert.AreEqual(row.OrderingKey, message.SessionId);
        Assert.AreEqual("application/json", message.ContentType);
        Assert.AreEqual("4bf92f3577b34da6a3ce929d0e0e4736", message.CorrelationId);
        Assert.AreEqual(row.InitiatedBy, message.ApplicationProperties[MessageProperties.InitiatedBy]);
        Assert.AreEqual(traceParent, message.ApplicationProperties[MessageProperties.TraceParent]);
        Assert.AreEqual(row.Payload, message.Body.ToString());
    }

    [TestMethod]
    public async Task RelayBatch_SendFails_LeavesRowsUnsentWithTheError()
    {
        var row = Row(TimeProvider.System.GetUtcNow().AddYears(-1));   // oldest, so it's in the first batch
        await AddAsync(row);
        var relay = Relay();

        var failure = await Assert.ThrowsAsync<ServiceBusException>(() => relay.RelayBatchAsync(new RecordingSender(fail: true), Ct));

        await using var scope = s_worker.Services.CreateAsyncScope();
        var stored = await scope.ServiceProvider.GetRequiredService<OrdersDbContext>().OutboxMessages.AsNoTracking().SingleAsync(r => r.Id == row.Id, Ct);
        Assert.IsNull(stored.SentAt);
        Assert.AreEqual(1, stored.Attempts);
        Assert.AreEqual(failure.Message, stored.LastError);
        await RelayUntilSentAsync(new RecordingSender(), row.Id);   // the next attempt sends it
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
        s_worker.Services.GetRequiredService<IServiceScopeFactory>(),
        Options.Create(new MessagingOptions { RelayBatchSize = 50 }),
        TimeProvider.System,
        NullLogger<OutboxRelay<OrdersDbContext>>.Instance);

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
        await using var scope = s_worker.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrdersDbContext>();
        db.OutboxMessages.AddRange(rows);
        await db.SaveChangesAsync(Ct);
    }

    private static OutboxMessage Row(DateTimeOffset occurredAt, Guid? id = null, string? traceParent = null) => new()
    {
        Id = id is { } fixedId ? Guid.Parse($"{Guid.NewGuid().ToString()[..24]}{fixedId.ToString()[24..]}") : Guid.CreateVersion7(occurredAt),
        Type = "orders.order-placed.v1",
        Payload = """{"orderId":"8b0d3a4e-1f0a-4b8e-9e1e-2f4a3c5d6e7f"}""",
        OrderingKey = Guid.NewGuid().ToString(),
        InitiatedBy = ApiFactory.NewObjectId(),
        OccurredAt = occurredAt,
        TraceParent = traceParent,
    };

    /// <summary>Records sent messages, or fails every send. The SDK's protected constructor exists for test doubles.</summary>
    private sealed class RecordingSender(bool fail = false, int batchCapacity = int.MaxValue) : ServiceBusSender
    {
        private readonly List<ServiceBusMessage> _sent = [];
        private readonly List<ServiceBusMessage> _batch = [];

        public IReadOnlyList<ServiceBusMessage> Sent => _sent;

        public override ValueTask<ServiceBusMessageBatch> CreateMessageBatchAsync(CancellationToken cancellationToken = default)
        {
            _batch.Clear();
            return ValueTask.FromResult(ServiceBusModelFactory.ServiceBusMessageBatch(
                batchSizeBytes: 0, batchMessageStore: _batch, batchOptions: new(), tryAddCallback: _ => _batch.Count < batchCapacity));
        }

        public override Task SendMessagesAsync(ServiceBusMessageBatch messageBatch, CancellationToken cancellationToken = default)
        {
            if (fail)
            {
                throw new ServiceBusException("The namespace is unreachable.", ServiceBusFailureReason.ServiceCommunicationProblem);
            }

            _sent.AddRange(_batch);
            return Task.CompletedTask;
        }
    }

    /// <summary>The relay's client is only used by its background loop, which these tests don't start.</summary>
    private sealed class UnusedClient : ServiceBusClient;
}
