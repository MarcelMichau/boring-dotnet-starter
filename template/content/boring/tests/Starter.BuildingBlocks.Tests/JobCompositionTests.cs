using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Polly.CircuitBreaker;
using Starter.Messaging;
using Starter.Modularity;
using Starter.Modularity.Jobs;
using Starter.Platform;
using Starter.Platform.Jobs;

namespace Starter.BuildingBlocks.Tests;

[TestClass]
public sealed class JobCompositionTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [DataRow("smoke-test", "platform")]
    [DataRow("send-invoices", "billing")]
    public void Compose_RejectsDuplicateNamesAndIdentifiesTheirOwners(string name, string firstOwner)
    {
        var job = JobDescription.For<ExampleJob>(name, schedule: null, JobAccess.None,
            _ => throw new InvalidOperationException("Catalog composition must not run job setup."));
        IModule[] modules = firstOwner == "platform"
            ? [new ExampleModule("orders", [job])]
            : [new ExampleModule(firstOwner, [job]), new ExampleModule("orders", [job])];

        var exception = Assert.ThrowsExactly<InvalidOperationException>(() => PlatformJobs.Compose(modules));
        Assert.AreEqual($"Duplicate Worker job '{name}' declared by '{firstOwner}' and 'orders'.", exception.Message);
    }

    [TestMethod]
    public void ExternalServices_MergeCallersAndRejectAmbiguousDeclarations()
    {
        var api = new ExampleModule("a", []) { ExternalServices = [new("rates", UseInApi: true)] };
        var worker = new ExampleModule("b", []) { ExternalServices = [new("rates", UseInWorker: true)] };
        Assert.AreEqual(new ExternalHttpService("rates", true, true), ExternalServices.Compose([api, worker]).Single());
        var conflict = worker with { ExternalServices = [new("rates", RequiresSecrets: true)] };
        Assert.ThrowsExactly<InvalidOperationException>(() => ExternalServices.Compose([api, conflict]));
        Assert.ThrowsExactly<InvalidOperationException>(() => ExternalServices.Compose(
            [api with { ExternalServices = [new("rates"), new("rates")] }]));
        Assert.ThrowsExactly<InvalidOperationException>(() => ExternalServices.Compose(
            [api with { ExternalServices = [new("invalid name")] }]));
        var job = JobDescription.For<ExampleJob>("update", null, JobAccess.None, _ => { }, externalServices: ["rates"]);
        Assert.ThrowsExactly<InvalidOperationException>(() => ExternalServices.Compose([api, new ExampleModule("c", [job])]));
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("http://example.org")]
    [DataRow("https://name@example.org")]
    [DataRow("https://example.org/path")]
    [DataRow("https://example.org/?key=private")]
    public void ExternalServices_InvalidOrigin_DoesNotEchoTheUrl(string? url)
    {
        var error = Assert.ThrowsExactly<InvalidOperationException>(() => ExternalServices.Origin("rates", url));
        StringAssert.Contains(error.Message, "ExternalServices:rates:Url");
        Assert.DoesNotContain("example.org", error.Message);
    }

    [TestMethod]
    public async Task SmokeTest_ClientRejectsTheRequest_FailsTheChecksInsteadOfThrowing()
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Testing" });
        builder.Configuration["Smoke:ApiBaseAddress"] = "http://api";
        builder.Configuration["Smoke:ProtectedPath"] = "/v1/orders";
        PlatformJobs.Smoke.Register(builder);
        var handler = new RejectingHandler();
        builder.Services.ConfigureHttpClientDefaults(http => http.ConfigurePrimaryHttpMessageHandler(() => handler));
        using var host = builder.Build();
        await using var scope = host.Services.CreateAsyncScope();

        var exitCode = await scope.ServiceProvider.GetRequiredService<IJob>().RunAsync(TestContext.CancellationToken);

        Assert.AreEqual(1, exitCode);
        Assert.AreEqual(2, handler.Requests);
    }

    private sealed class RejectingHandler : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            throw new BrokenCircuitException();
        }
    }

    private sealed class ExampleJob : IJob
    {
        public Task<int> RunAsync(CancellationToken cancellationToken) => Task.FromResult(0);
    }

    private sealed record ExampleModule(string Name, IReadOnlyList<JobDescription> Jobs) : IModule
    {
        public IReadOnlyList<ExternalHttpService> ExternalServices { get; init; } = [];
        public MessagingDescription Messaging => throw new NotSupportedException();
        public IReadOnlyList<string> Permissions => [];
        public void AddApi(IHostApplicationBuilder builder) => throw new NotSupportedException();
        public void MapApi(IEndpointRouteBuilder api) => throw new NotSupportedException();
        public void AddWorker(IHostApplicationBuilder builder) => throw new NotSupportedException();
        public void AddMigrations(IHostApplicationBuilder builder) => throw new NotSupportedException();
    }
}
