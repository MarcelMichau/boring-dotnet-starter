using Starter.ModuleName.Persistence;
using Starter.Testing;

namespace Starter.ModuleName.IntegrationTests;

[TestClass]
public static class ModuleNameApi
{
    private static readonly ModuleApiFixture s_fixture = new();

    public static ApiFactory Api => s_fixture.Api;

    [AssemblyInitialize]
    public static Task StartAsync(TestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return s_fixture.StartAsync<TestAppHost.TestAppHost, ModuleNameDbContext>(context.CancellationToken);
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
}
