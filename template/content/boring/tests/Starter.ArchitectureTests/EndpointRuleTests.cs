using System.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Starter.Testing;

namespace Starter.ArchitectureTests;

/// <summary>
/// Endpoint rules, read from the API's EndpointDataSource in a test host (design-testing.md, layer 4, rules 8-12).
/// No database needed.
/// </summary>
[TestClass]
public sealed class EndpointRuleTests
{
    private static ApiFactory s_api = null!;

    [ClassInitialize]
    public static void Start(TestContext context) => s_api = new ApiFactory();

    [ClassCleanup]
    public static void Stop() => s_api.Dispose();

    [TestMethod]
    [DataRow("/health/live")]
    [DataRow("/health/ready")]
    public async Task HealthEndpoints_AnonymousCaller_ReturnHealthy(string path)
    {
        using var client = s_api.CreateClient();

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.AreEqual("Healthy", await response.Content.ReadAsStringAsync(TestContext.CancellationToken));
    }

    // Rule 8: every endpoint except health declares a permission.
    [TestMethod]
    public void Endpoints_ExceptHealth_RequireAuthorization()
    {
        // TODO(phase 2): require the module permission policy specifically, once authorization exists.
        var violations = Endpoints()
            .Where(endpoint => !endpoint.RoutePattern.RawText!.StartsWith("/health", StringComparison.Ordinal))
            .Where(endpoint => endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Count == 0
                               || endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            .Select(endpoint => $"{endpoint.DisplayName} declares no permission")
            .ToList();

        DependencyRuleTests.AssertNoViolations(violations, "Every endpoint except health declares a permission (rule 8).");
    }

    [TestMethod]
    public void HealthEndpoints_Metadata_AllowAnonymous()
    {
        var health = Endpoints().Where(endpoint => endpoint.RoutePattern.RawText!.StartsWith("/health", StringComparison.Ordinal)).ToList();

        Assert.HasCount(2, health);
        foreach (var endpoint in health)
        {
            Assert.IsNotNull(endpoint.Metadata.GetMetadata<IAllowAnonymous>(), $"{endpoint.DisplayName} must allow anonymous callers (probes).");
        }
    }

    public TestContext TestContext { get; set; } = null!;

    private static List<RouteEndpoint> Endpoints() =>
        [.. s_api.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()];
}
