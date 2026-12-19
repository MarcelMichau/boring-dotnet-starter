using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Starter.Modularity;
using Starter.Testing;

namespace Starter.ArchitectureTests;

[TestClass]
public sealed class AuthorizationPolicyTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task Endpoints_DefaultPolicyAllowsEveryone_StillDenyCallersWithoutThePermission()
    {
        await using var api = new PermissiveDefaultPolicyApi();
        var failures = await AuthorizationMatrix.RunDenialsAsync(api, TestContext.CancellationToken);

        DependencyRuleTests.AssertNoViolations(failures, "RequirePermission enforces its policy without relying on the default policy.");
    }

    [TestMethod]
    public async Task RunDenialsAsync_EndpointChecksOnlyRole_ReportsUserWithWrongScope()
    {
        await using var api = new PermissiveDefaultPolicyApi(addProbe: true);
        var failures = await AuthorizationMatrix.RunDenialsAsync(api, TestContext.CancellationToken);

        Assert.HasCount(1, failures, string.Join(Environment.NewLine, failures));
        StringAssert.Contains(failures[0], "GET /probe");
        StringAssert.Contains(failures[0], "scope Unrelated.Permission, user role Probe.Auditor");
        StringAssert.Contains(failures[0], "204, expected 403");
    }

    private sealed class PermissiveDefaultPolicyApi(bool addProbe = false) : ApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services =>
            {
                services.PostConfigure<AuthorizationOptions>(options =>
                    options.DefaultPolicy = new AuthorizationPolicyBuilder().RequireAssertion(_ => true).Build());
                if (addProbe)
                {
                    services.AddSingleton<IStartupFilter, RoleOnlyEndpoint>();
                }
            });
        }
    }

    private sealed class RoleOnlyEndpoint : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.UseEndpoints(endpoints => endpoints.MapGet("/probe", () => Results.NoContent())
                .WithMetadata(new RequiredPermissionMetadata("Probe.Read", "Probe.Auditor"))
                .RequireAuthorization(policy => policy.RequireRole("Probe.Auditor")));
        };
    }
}
