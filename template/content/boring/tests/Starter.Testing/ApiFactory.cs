using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Starter.Testing;

/// <summary>
/// The real Starter.Api in-process, running as the <c>Testing</c> environment (design-testing.md, layer 2).
/// </summary>
public class ApiFactory : WebApplicationFactory<Program>
{
    public const string TestingEnvironment = "Testing";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseEnvironment(TestingEnvironment);
    }
}
