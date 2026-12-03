using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Starter.Modularity.Idempotency;
using Starter.Orders.Persistence;
using Starter.Testing;

namespace Starter.Orders.IntegrationTests;

/// <summary>
/// The assembly fixture: one SQL Server container, migrated once, and one in-process API shared by every test class.
/// Tests create their own data and never assume empty tables.
/// </summary>
[TestClass]
public static class OrdersApi
{
    private static SqlServerFixture? s_sql;
    private static MetricTagRecorder? s_metrics;
    private static ApiFactory? s_api;

    public static ApiFactory Api => s_api ?? throw new InvalidOperationException("The assembly fixture didn't start.");

    public static SqlServerFixture Sql => s_sql ?? throw new InvalidOperationException("The assembly fixture didn't start.");

    [AssemblyInitialize]
    public static async Task StartAsync(TestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        s_metrics = new MetricTagRecorder();   // rule 18 over every test in the assembly
        try
        {
            s_sql = await SqlServerFixture.StartAsync<TestAppHost.TestAppHost>(context.CancellationToken);
            s_api = new ApiFactory(s_sql.Settings);

            // The same migrations the MigrationService applies: platform first, then the module.
            await using var scope = s_api.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<PlatformDbContext>().Database.MigrateAsync(context.CancellationToken);
            await scope.ServiceProvider.GetRequiredService<OrdersDbContext>().Database.MigrateAsync(context.CancellationToken);
        }
        catch
        {
            await StopAsync();
            throw;
        }
    }

    [AssemblyCleanup]
    public static async Task StopAsync()
    {
        var violations = s_metrics?.Violations ?? [];
        s_metrics?.Dispose();
        s_metrics = null;

        if (s_api is not null)
        {
            await s_api.DisposeAsync();
            s_api = null;
        }

        if (s_sql is not null)
        {
            await s_sql.DisposeAsync();
            s_sql = null;
        }

        if (violations.Count > 0)
        {
            throw new AssertFailedException($"Metrics keep to rule 18 (starter.* names, allow-listed tags):{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
        }
    }

    /// <summary>A scope on the API's services, to inspect the database the way the module sees it.</summary>
    internal static async Task<T> QueryAsync<T>(Func<OrdersDbContext, Task<T>> query)
    {
        ArgumentNullException.ThrowIfNull(query);
        await using var scope = Api.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<OrdersDbContext>());
    }
}
