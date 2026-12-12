using Microsoft.Extensions.DependencyInjection;
using Starter.Orders.Persistence;
using Starter.Testing;

namespace Starter.Orders.IntegrationTests;

[TestClass]
public static class OrdersApi
{
    private static readonly ModuleApiFixture s_fixture = new();

    public static ApiFactory Api => s_fixture.Api;

    public static SqlServerFixture Sql => s_fixture.Sql;

    [AssemblyInitialize]
    public static Task StartAsync(TestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return s_fixture.StartAsync<TestAppHost.TestAppHost, OrdersDbContext>(context.CancellationToken);
    }

    [AssemblyCleanup]
    public static async Task StopAsync()
    {
        await using var fixture = s_fixture;
        if (fixture.MetricViolations is { Count: > 0 } violations)
        {
            Assert.Fail($"Metrics keep to rule 18 (starter.* names, allow-listed tags):{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
        }
    }

    internal static async Task<T> QueryAsync<T>(Func<OrdersDbContext, Task<T>> query)
    {
        ArgumentNullException.ThrowIfNull(query);
        await using var scope = Api.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<OrdersDbContext>());
    }
}
