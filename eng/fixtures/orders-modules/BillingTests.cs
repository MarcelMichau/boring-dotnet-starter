using System.Net;
using System.Text.Json;
using Acme.Shop.Billing.Contracts;
using Acme.Shop.Billing.Persistence;
using Acme.Shop.Messaging;
using Acme.Shop.Modularity.Idempotency;
using Acme.Shop.Orders.Contracts.IntegrationEvents;
using Acme.Shop.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Acme.Shop.Billing.IntegrationTests;

internal sealed class BillingFactory(IReadOnlyDictionary<string, string?> settings) : ApiFactory(settings)
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IRates>();
            services.AddSingleton<IRates, RecoveringRates>();
        });
    }

    private sealed class RecoveringRates : IRates
    {
        private int _calls;
        public Task<string?> TodayAsync(CancellationToken ct) =>
            Task.FromResult<string?>(Interlocked.Increment(ref _calls) == 1 ? null : "recovered");
    }
}

[TestClass]
public sealed class BillingTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task Rates_UnavailableThenRecovered_AbandonsClaimAndReplaysSuccess()
    {
        var ct = TestContext.CancellationToken;
        using var client = BillingApi.Api.CreateUserClient(BillingPermissions.Write);
        client.DefaultRequestHeaders.Add(IdempotencyEndpoints.HeaderName, Guid.NewGuid().ToString());
        var path = new Uri("/v1/billing/rates", UriKind.Relative);
        using var outage = await client.PostAsync(path, null, ct);
        await HttpAssert.ProblemAsync(HttpStatusCode.ServiceUnavailable, "rates.offline", outage);
        Assert.AreEqual(TimeSpan.FromSeconds(3), outage.Headers.RetryAfter?.Delta);
        using var success = await client.PostAsync(path, null, ct);
        using var replay = await client.PostAsync(path, null, ct);
        await HttpAssert.StatusAsync(HttpStatusCode.OK, success);
        Assert.IsTrue(replay.Headers.Contains(IdempotencyEndpoints.ReplayedHeaderName));
        Assert.AreEqual(await success.Content.ReadAsStringAsync(ct), await replay.Content.ReadAsStringAsync(ct));
        await using var scope = BillingApi.Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
        Assert.AreEqual(1, await db.Items.CountAsync(item => item.Name.StartsWith("rate-recovered-"), ct));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task PaidJob_ValidatesKeyBeforeRunning(bool supplied)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = ApiFactory.TestingEnvironment });
        builder.Configuration["ExternalSecrets:Enabled"] = "true";
        builder.Configuration["Rates:ApiKey"] = supplied ? "synthetic" : null;
        new BillingModule().Jobs.Single().Register(builder);
        using var host = builder.Build();
        var validator = host.Services.GetRequiredService<IAsyncStartupValidator>();
        if (supplied)
        {
            await validator.ValidateAsync(TestContext.CancellationToken);
            using var client = host.Services.GetRequiredService<IHttpClientFactory>().CreateClient("rates");
            Assert.AreEqual("synthetic", client.DefaultRequestHeaders.GetValues("X-Api-Key").Single());
        }
        else
        {
            var error = await Assert.ThrowsExactlyAsync<OptionsValidationException>(async () =>
                await validator.ValidateAsync(TestContext.CancellationToken));
            StringAssert.Contains(error.Message, "Rates:ApiKey");
        }
    }

    [TestMethod]
    public async Task Rates_InvalidBudget_FailsJobStartupOnce()
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = ApiFactory.TestingEnvironment });
        builder.Configuration["ExternalSecrets:Enabled"] = "false";
        builder.Configuration["Rates:Retries"] = "5";
        new BillingModule().Jobs.Single().Register(builder);
        using var host = builder.Build();

        var error = await Assert.ThrowsExactlyAsync<OptionsValidationException>(() => host.StartAsync(TestContext.CancellationToken));
        Assert.AreEqual("Rates:Retries must be 1 or 2.", error.Failures.Single());
    }

    [TestMethod]
    public async Task Rates_FailureIsNotCached_SuccessIsShared()
    {
        var ct = TestContext.CancellationToken;
        using var services = new ServiceCollection().AddHybridCache().Services.BuildServiceProvider();
        var handler = new RecoveringHandler();
        using var client = new HttpClient(handler) { BaseAddress = new Uri("https://rates.example.invalid") };
        var rates = new Rates(client, services.GetRequiredService<HybridCache>());
        Assert.IsNull(await rates.TodayAsync(ct));
        Assert.AreEqual("daily", await rates.TodayAsync(ct));
        Assert.AreEqual("daily", await rates.TodayAsync(ct));
        Assert.AreEqual(2, handler.Count);
    }

    private sealed class RecoveringHandler : HttpMessageHandler
    {
        public int Count { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(++Count == 1 ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("daily") });
    }

    [TestMethod]
    public async Task Orders_RealPublication_DispatchesOnlyOnce()
    {
        var ct = TestContext.CancellationToken;
        var module = new BillingModule();
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = ApiFactory.TestingEnvironment });
        builder.Configuration.AddInMemoryCollection(BillingApi.Fixture.Sql.Settings);
        builder.Services.AddIntegrationEventDispatch(BillingApi.Fixture.RegistryFor(module.Messaging));
        module.AddWorker(builder);
        using var host = builder.Build();
        var dispatch = host.Services.GetRequiredService<IntegrationEventDispatcher>();
        var order = new OrderPlacedV1(Guid.NewGuid(), "test", 1m, TimeProvider.System.GetUtcNow());
        var body = JsonSerializer.SerializeToUtf8Bytes(order, OrdersIntegrationEventsJsonContext.Default.OrderPlacedV1);
        var message = new IncomingMessage(Guid.NewGuid().ToString(), OrderPlacedV1.Subject, body, "test");
        Assert.IsTrue(await dispatch.DispatchAsync(module.Name, message, ct) is Handled);
        Assert.IsTrue(await dispatch.DispatchAsync(module.Name, message, ct) is Duplicate);
    }
}
