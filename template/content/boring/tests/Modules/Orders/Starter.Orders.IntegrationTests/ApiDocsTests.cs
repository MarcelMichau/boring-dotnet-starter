using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using Starter.Orders.Contracts;
using Starter.Testing;

namespace Starter.Orders.IntegrationTests;

[TestClass]
public sealed class ApiDocsTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task OpenApi_NoDocsClient_UsesABearerScheme()
    {
        var document = await DocumentAsync(new Dictionary<string, string?>());

        var schemes = document["components"]!["securitySchemes"]!.AsObject();
        Assert.AreEqual("http", schemes["Bearer"]!["type"]!.GetValue<string>());
        Assert.IsFalse(schemes.ContainsKey("Entra"));
    }

    [TestMethod]
    public async Task OpenApi_DocsClientWired_UsesEntraAuthorizationCodeWithTheApiScopes()
    {
        var document = await DocumentAsync(new Dictionary<string, string?>
        {
            ["AzureAd:TenantId"] = "00000000-0000-0000-0000-0000000000aa",
            ["Api:Docs:OAuth:ClientId"] = "00000000-0000-0000-0000-0000000000bb",
            ["Api:Docs:OAuth:ScopePrefix"] = "api://acme-api-dev",
        });

        var scheme = document["components"]!["securitySchemes"]!["Entra"]!;
        Assert.AreEqual("oauth2", scheme["type"]!.GetValue<string>());
        var flow = scheme["flows"]!["authorizationCode"]!;
        Assert.AreEqual("https://login.microsoftonline.com/00000000-0000-0000-0000-0000000000aa/oauth2/v2.0/authorize", flow["authorizationUrl"]!.GetValue<string>());
        Assert.AreEqual("https://login.microsoftonline.com/00000000-0000-0000-0000-0000000000aa/oauth2/v2.0/token", flow["tokenUrl"]!.GetValue<string>());
        var scopes = flow["scopes"]!.AsObject().Select(scope => scope.Key).ToList();
        CollectionAssert.IsSubsetOf(OrdersPermissions.All.Select(p => $"api://acme-api-dev/{p}").ToList(), scopes);

        var placeOrder = document["paths"]!["/v1/orders"]!["post"]!["security"]![0]!["Entra"]!.AsArray().Select(s => s!.GetValue<string>());
        CollectionAssert.AreEqual(new[] { $"api://acme-api-dev/{OrdersPermissions.Write}" }, placeOrder.ToArray());
    }

    [TestMethod]
    public async Task OpenApi_DocsAuthorityConfigured_SignsInAgainstThatAuthority()
    {
        var document = await DocumentAsync(new Dictionary<string, string?>
        {
            ["Api:Docs:OAuth:ClientId"] = "00000000-0000-0000-0000-0000000000bb",
            ["Api:Docs:OAuth:ScopePrefix"] = "api://acme-api-dev",
            ["Api:Docs:OAuth:Authority"] = "https://contoso.ciamlogin.com/00000000-0000-0000-0000-0000000000cc/",
        });

        var flow = document["components"]!["securitySchemes"]!["Entra"]!["flows"]!["authorizationCode"]!;
        Assert.AreEqual("https://contoso.ciamlogin.com/00000000-0000-0000-0000-0000000000cc/oauth2/v2.0/authorize", flow["authorizationUrl"]!.GetValue<string>());
        Assert.AreEqual("https://contoso.ciamlogin.com/00000000-0000-0000-0000-0000000000cc/oauth2/v2.0/token", flow["tokenUrl"]!.GetValue<string>());
    }

    [TestMethod]
    public async Task Api_DocsAuthorityNotHttps_FailsAtStartup()
    {
        var settings = OrdersApi.Sql.Settings.Concat(new Dictionary<string, string?>
        {
            ["Api:Docs:OAuth:Authority"] = "http://contoso.ciamlogin.com/00000000-0000-0000-0000-0000000000cc",
        }).ToDictionary();
        await using var api = new ApiFactory(settings);

        var error = Assert.ThrowsExactly<OptionsValidationException>(() => api.CreateClient());

        StringAssert.Contains(error.Message, "Api:Docs:OAuth:Authority");
    }

    private async Task<JsonNode> DocumentAsync(Dictionary<string, string?> settings)
    {
        settings["Api:Docs:Enabled"] = "true";
        await using var api = new ApiFactory(OrdersApi.Sql.Settings.Concat(settings).ToDictionary());
        using var client = api.CreateClient();
        using var response = await client.GetAsync(new Uri("/openapi/v1.json", UriKind.Relative), TestContext.CancellationToken);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.CancellationToken))!;
    }
}
