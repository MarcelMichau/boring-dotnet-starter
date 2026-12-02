using System.Net.Http.Json;
using Aspire.Hosting;
using Aspire.Hosting.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

[TestClass]
public sealed class SqlFixture
{
    private static DistributedApplication? _sqlHost;
    private static WebApplicationFactory<Program>? _api;
    private static int _arrivals;
    private static readonly TaskCompletionSource BothTestsStarted =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    [AssemblyInitialize]
    public static async Task Initialize(TestContext context)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(6));
        var token = timeout.Token;
        var builder = DistributedApplicationTestingBuilder.Create();
        builder.AddSqlServer("sql").AddDatabase("orders");

        try
        {
            _sqlHost = await builder.BuildAsync(token);
            await _sqlHost.StartAsync(token);
            await _sqlHost.ResourceNotifications.WaitForResourceHealthyAsync("orders", token);
            var connection = await _sqlHost.GetConnectionStringAsync("orders", token)
                ?? throw new InvalidOperationException("The orders database has no connection string.");

            _api = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
                host.UseEnvironment("Testing").ConfigureAppConfiguration((_, configuration) =>
                    configuration.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["ConnectionStrings:orders"] = connection,
                    })));

            await using var scope = _api.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<OrdersDbContext>();
            await db.Database.MigrateAsync(token);
            Assert.HasCount(1, await db.Database.GetAppliedMigrationsAsync(token));
            context.WriteLine("One Orders migration applied to the assembly SQL fixture.");
        }
        catch
        {
            await Cleanup();
            throw;
        }
    }

    [AssemblyCleanup]
    public static async Task Cleanup()
    {
        if (_api is not null)
        {
            await _api.DisposeAsync();
            _api = null;
        }

        if (_sqlHost is not null)
        {
            await _sqlHost.DisposeAsync();
            _sqlHost = null;
        }
    }

    internal static async Task RoundTripAsync()
    {
        if (Interlocked.Increment(ref _arrivals) == 2)
            BothTestsStarted.SetResult();
        await BothTestsStarted.Task.WaitAsync(TimeSpan.FromSeconds(15));

        using var client = _api!.CreateClient();
        var id = Guid.NewGuid();
        using var created = await client.PostAsync($"/orders/{id}", content: null);
        Assert.AreEqual(System.Net.HttpStatusCode.NoContent, created.StatusCode);
        Assert.AreEqual(id, await client.GetFromJsonAsync<Guid>($"/orders/{id}"));
    }
}
