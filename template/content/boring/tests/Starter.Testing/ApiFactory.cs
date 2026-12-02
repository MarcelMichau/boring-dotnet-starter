using System.Net.Http.Headers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Starter.Testing;

/// <summary>
/// The real Starter.Api in-process, running as the <c>Testing</c> environment (design-testing.md, layer 2), trusting
/// <see cref="TestTokens"/>. Extra settings (a connection string, a flag, a tighter limit) override the app's files.
/// </summary>
public class ApiFactory(IReadOnlyDictionary<string, string?>? settings = null) : WebApplicationFactory<Program>
{
    public const string TestingEnvironment = "Testing";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseEnvironment(TestingEnvironment);
        foreach (var (key, value) in TestTokens.ApiSettings.Concat(settings ?? new Dictionary<string, string?>()))
        {
            builder.UseSetting(key, value);
        }
    }

    /// <summary>A client calling as a user (delegated token) with the given scopes.</summary>
    public HttpClient CreateUserClient(params string[] scopes) => CreateClientWith(TestTokens.ForUser(NewObjectId(), scopes));

    /// <summary>A client calling as a user with a known object ID, e.g. to assert the audit actor.</summary>
    public HttpClient CreateUserClientAs(string objectId, params string[] scopes) => CreateClientWith(TestTokens.ForUser(objectId, scopes));

    /// <summary>A client calling as a service (app-only token) with the given app roles.</summary>
    public HttpClient CreateServiceClient(params string[] roles) => CreateClientWith(TestTokens.ForService(NewObjectId(), roles));

    public static string NewObjectId() => Guid.NewGuid().ToString();

    private HttpClient CreateClientWith(string token)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }
}
