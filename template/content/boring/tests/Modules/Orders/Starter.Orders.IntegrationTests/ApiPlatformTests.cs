using System.Diagnostics;
using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Starter.Orders.Contracts;
using Starter.Testing;

namespace Starter.Orders.IntegrationTests;

/// <summary>Cross-cutting behaviour of the API pipeline, observed through an Orders endpoint.</summary>
[TestClass]
public sealed class ApiPlatformTests
{
    public TestContext TestContext { get; set; } = null!;

    private CancellationToken Ct => TestContext.CancellationToken;

    [TestMethod]
    public async Task AnyEndpoint_NoToken_Returns401AsProblemDetails()
    {
        using var client = OrdersApi.Api.CreateClient();

        using var response = await client.GetAsync(new Uri($"/v1/orders/{Guid.NewGuid()}", UriKind.Relative), Ct);

        await HttpAssert.ProblemAsync(HttpStatusCode.Unauthorized, code: null, response);
    }

    [TestMethod]
    public async Task AnyEndpoint_TooManyRequestsFromOneCaller_Returns429WithRetryAfter()
    {
        var settings = OrdersApi.Sql.Settings.Concat(new Dictionary<string, string?>
        {
            ["Api:RateLimiting:TokenLimit"] = "2",
            ["Api:RateLimiting:TokensPerPeriod"] = "1",
            ["Api:RateLimiting:ReplenishmentPeriod"] = "01:00:00",
        }).ToDictionary();
        await using var api = new ApiFactory(settings);
        using var client = api.CreateUserClient(OrdersPermissions.Read);
        using var other = api.CreateUserClient(OrdersPermissions.Read);
        var path = new Uri($"/v1/orders/{Guid.NewGuid()}", UriKind.Relative);

        for (var i = 0; i < 2; i++)
        {
            using var allowed = await client.GetAsync(path, Ct);
            await HttpAssert.StatusAsync(HttpStatusCode.NotFound, allowed);
        }

        using var limited = await client.GetAsync(path, Ct);
        using var otherCaller = await other.GetAsync(path, Ct);

        await HttpAssert.ProblemAsync(HttpStatusCode.TooManyRequests, "rate-limit.exceeded", limited);
        Assert.IsNotNull(limited.Headers.RetryAfter);
        await HttpAssert.StatusAsync(HttpStatusCode.NotFound, otherCaller);   // partitioned per caller
    }

    [TestMethod]
    public async Task AnyEndpoint_AuthenticatedCaller_TagsTheRequestSpanWithEnduserId()
    {
        var caller = ApiFactory.NewObjectId();
        var tagged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Microsoft.AspNetCore",
            Sample = (ref _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                if (activity.GetTagItem("enduser.id") as string == caller)
                {
                    tagged.TrySetResult();
                }
            },
        };
        ActivitySource.AddActivityListener(listener);
        using var client = OrdersApi.Api.CreateUserClientAs(caller, OrdersPermissions.Read);

        using var response = await client.GetAsync(new Uri($"/v1/orders/{Guid.NewGuid()}", UriKind.Relative), Ct);

        // The server stops the request activity after the client has the response, so wait for it.
        await tagged.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
    }

    [TestMethod]
    public async Task AnyEndpoint_AuthenticatedCaller_LogsCarryEnduserId()
    {
        var caller = ApiFactory.NewObjectId();
        using var api = OrdersApi.Api.WithWebHostBuilder(host => host.ConfigureLogging(logging =>
            logging.AddFakeLogging().AddFilter<FakeLoggerProvider>(null, LogLevel.Information)));   // Testing's default is Warning
        using var client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", TestTokens.ForUser(caller, OrdersPermissions.Read));

        using var response = await client.GetAsync(new Uri($"/v1/orders/{Guid.NewGuid()}", UriKind.Relative), Ct);

        // ASP.NET Core's endpoint log runs inside UseCallerTelemetry's scope.
        var executing = api.Services.GetRequiredService<FakeLogCollector>().GetSnapshot()
            .First(record => record.Category == "Microsoft.AspNetCore.Routing.EndpointMiddleware");
        var scope = executing.Scopes.OfType<IEnumerable<KeyValuePair<string, object?>>>().SelectMany(pairs => pairs).ToList();
        CollectionAssert.Contains(scope, new KeyValuePair<string, object?>("enduser.id", caller));
        CollectionAssert.Contains(scope, new KeyValuePair<string, object?>("starter.caller.type", "user"));
    }

    [TestMethod]
    public async Task AnyEndpoint_UnsupportedApiVersion_IsNotServed()
    {
        using var client = OrdersApi.Api.CreateUserClient(OrdersPermissions.Read);

        using var response = await client.GetAsync(new Uri($"/v9/orders/{Guid.NewGuid()}", UriKind.Relative), Ct);

        Assert.IsTrue(response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound, $"Got {(int)response.StatusCode}");
    }
}
