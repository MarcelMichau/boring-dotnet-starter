using System.Net;
using System.Text.Json.Nodes;
using Starter.Testing;

namespace Starter.ContractTests;

/// <summary>
/// OpenAPI drift (design-testing.md, layer 5): the document the API serves matches the committed <c>openapi/v1.json</c>,
/// so every API change shows up in review. The in-process API produces it: Microsoft's build-time generator would start
/// the API without the connection strings Aspire supplies.
/// </summary>
[TestClass]
public sealed class OpenApiTests
{
    // The API registers its DbContexts at startup but never connects while serving the document.
    private const string UnusedSqlConnection = "Server=localhost;Database=unused;User ID=unused;Password=unused;TrustServerCertificate=true";

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task OpenApiDocument_MatchesTheCommittedDocument()
    {
        await using var api = new ApiFactory(new Dictionary<string, string?>
        {
            ["Api:Docs:Enabled"] = "true",
            ["ConnectionStrings:app-db"] = UnusedSqlConnection,
        });
        using var client = api.CreateClient();

        using var response = await client.GetAsync(new Uri("/openapi/v1.json", UriKind.Relative), TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        var document = JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.CancellationToken))!;
        Snapshots.AssertMatches("openapi/v1.json", document, "OpenAPI document");
    }
}
