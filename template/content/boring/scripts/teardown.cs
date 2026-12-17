#!/usr/bin/env -S dotnet --
#:include shared/Out.cs
#:include shared/Shell.cs
#:include shared/Tenant.cs
#:package System.CommandLine
#:package Azure.Identity
#:package Azure.ResourceManager.AppContainers
#:package Azure.ResourceManager.Resources
#:package Microsoft.Graph

using System.CommandLine;
using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Azure;
using Azure.Core;
using Azure.Identity;
using Azure.ResourceManager;
using Azure.ResourceManager.AppContainers;
using Azure.ResourceManager.Resources;
using Microsoft.Graph;
using Microsoft.Graph.Models.ODataErrors;

var environment = new Option<string>("--environment") { Description = "Target environment: dev or prod.", Required = true };
environment.AcceptOnlyFromAmong("dev", "prod");
var subscription = new Option<Guid>("--subscription") { Description = "Azure subscription ID.", Required = true };
var tenant = new Option<Guid?>("--tenant") { Description = "Entra tenant ID. Default: the subscription's tenant." };
var whatIf = new Option<bool>("--what-if") { Description = "Print the plan; change nothing." };
//#if (ci == "github")
var repository = new Option<string?>("--repository") { Description = "GitHub repository as owner/name. Default: the current directory's repository (gh repo view)." };
//#endif

var root = new RootCommand("Remove an environment created by bootstrap.cs and aspire deploy.") { environment, subscription, tenant, whatIf };
//#if (ci == "github")
root.Options.Add(repository);
//#endif

root.SetAction(async (parse, cancellationToken) =>
{
    var env = parse.GetValue(environment)!;
    var subscriptionId = parse.GetValue(subscription);
    var appName = "Starter".ToLowerInvariant().Replace('.', '-');
    var resourceGroup = $"rg-{appName}-{env}";
    string[] registrations = [$"{appName}-api-{env}", $"{appName}-docs-{env}"];
    var tenantId = parse.GetValue(tenant) ?? await Tenant.ForSubscriptionAsync(subscriptionId, cancellationToken);
//#if (ci == "github")
    var repo = parse.GetValue(repository);
//#endif

    Out.Step($"Plan for {env} (tenant {tenantId}, subscription {subscriptionId})");
    Out.Detail($"1. delete and purge the Entra app registrations {string.Join(", ", registrations)}");
    Out.Detail($"2. delete the container apps and jobs in {resourceGroup}, then its Container Apps environments");
    Out.Detail($"3. delete the resource group {resourceGroup} (with the deploy identity), then purge its soft-deleted Key Vaults unless purge protection keeps them");
    var deploymentState = DeploymentState.Find(env, subscriptionId, resourceGroup);
    Out.Detail($"4. delete this machine's Aspire deployment state for '{env}' that points at {resourceGroup}, so the next aspire deploy provisions again{(deploymentState.Count == 0 ? ": none found" : "")}");
    foreach (var file in deploymentState)
    {
        Out.Detail($"   {file}");
    }

//#if (ci == "github")
    Out.Detail($"5. delete the deploy variables of GitHub Environment '{env}' in {repo ?? "the current repository"}");
//#endif
    if (parse.GetValue(whatIf))
    {
        Out.Step("What-if: nothing was changed.");
        return 0;
    }

    var credential = new DefaultAzureCredential(new DefaultAzureCredentialOptions { TenantId = tenantId.ToString() });

    Out.Step("1. Entra app registrations");
    using var graph = new GraphServiceClient(credential, ["https://graph.microsoft.com/.default"]);
    foreach (var uniqueName in registrations)
    {
        await DeleteRegistrationAsync(graph, uniqueName, cancellationToken);
    }

    var arm = new ArmClient(credential, subscriptionId.ToString());
    var sub = arm.GetSubscriptionResource(SubscriptionResource.CreateResourceIdentifier(subscriptionId.ToString()));
    if (!(await sub.GetResourceGroups().ExistsAsync(resourceGroup, cancellationToken)).Value)
    {
        Out.Step($"2-3. Resource group {resourceGroup} doesn't exist; nothing to delete in Azure");
    }
    else
    {
        var group = (await sub.GetResourceGroupAsync(resourceGroup, cancellationToken)).Value;

        Out.Step("2. Container apps, jobs and environments");
        await foreach (var app in group.GetContainerApps().GetAllAsync(cancellationToken))
        {
            Out.Detail($"container app {app.Data.Name}");
            await app.DeleteAsync(WaitUntil.Completed, cancellationToken);
        }

        await foreach (var job in group.GetContainerAppJobs().GetAllAsync(cancellationToken))
        {
            Out.Detail($"job {job.Data.Name}");
            await job.DeleteAsync(WaitUntil.Completed, cancellationToken);
        }

        await foreach (var managedEnvironment in group.GetContainerAppManagedEnvironments().GetAllAsync(cancellationToken))
        {
            Out.Detail($"environment {managedEnvironment.Data.Name}");
            await DeleteEnvironmentAsync(group, managedEnvironment.Data.Name, cancellationToken);
        }

        var vaults = new List<(string Name, string Location)>();
        await foreach (var vault in group.GetGenericResourcesAsync("resourceType eq 'Microsoft.KeyVault/vaults'", cancellationToken: cancellationToken))
        {
            vaults.Add((vault.Data.Name, vault.Data.Location.Name));
        }

        Out.Step($"3. Resource group {resourceGroup}");
        await group.DeleteAsync(WaitUntil.Completed, cancellationToken: cancellationToken);
        Out.Detail("deleted");

        foreach (var (name, location) in vaults)
        {
            await PurgeVaultAsync(credential, subscriptionId, name, location, cancellationToken);
        }
    }

    Out.Step($"4. Aspire deployment state for '{env}' on this machine");
    foreach (var file in DeploymentState.Find(env, subscriptionId, resourceGroup))
    {
        File.Delete(file);
        Out.Detail($"{file}: deleted");
    }

//#if (ci == "github")
    repo ??= Shell.Run("gh", ["repo", "view", "--json", "nameWithOwner", "--jq", ".nameWithOwner"]).Trim();
    Out.Step($"5. GitHub Environment '{env}' variables in {repo}");
    foreach (var name in new[] { "AZURE_CLIENT_ID", "AZURE_TENANT_ID", "AZURE_SUBSCRIPTION_ID", "Azure__SubscriptionId", "Azure__TenantId", "Azure__Location", "Azure__ResourceGroup", "Parameters__dev_allowed_ips" })
    {
        try
        {
            Shell.Run("gh", ["variable", "delete", name, "--env", env, "--repo", repo]);
            Out.Detail($"{name} deleted");
        }
        catch (InvalidOperationException exception) when (exception.Message.Contains("404", StringComparison.Ordinal) || exception.Message.Contains("not found", StringComparison.OrdinalIgnoreCase))
        {
        }
    }

//#endif
    Out.Step("Done");
    return 0;
});

return await root.Parse(args).InvokeAsync();

static async Task DeleteRegistrationAsync(GraphServiceClient graph, string uniqueName, CancellationToken cancellationToken)
{
    var deletedNow = false;
    try
    {
        var application = await graph.ApplicationsWithUniqueName(uniqueName).GetAsync(cancellationToken: cancellationToken);
        if (application?.Id is { } id)
        {
            await graph.Applications[id].DeleteAsync(cancellationToken: cancellationToken);
            deletedNow = true;
            Out.Detail($"{uniqueName}: deleted");
        }
    }
    catch (ODataError error) when (error.ResponseStatusCode == 404)
    {
        Out.Detail($"{uniqueName}: no active registration");
    }

    for (var attempt = 1; attempt <= (deletedNow ? 12 : 1); attempt++)
    {
        var deleted = await graph.Directory.DeletedItems.GraphApplication.GetAsync(cancellationToken: cancellationToken);
        if (deleted?.Value?.FirstOrDefault(item => item.UniqueName == uniqueName)?.Id is { } deletedId)
        {
            await graph.Directory.DeletedItems[deletedId].DeleteAsync(cancellationToken: cancellationToken);
            Out.Detail($"{uniqueName}: purged");
            return;
        }

        if (deletedNow)
        {
            await Task.Delay(TimeSpan.FromSeconds(10), cancellationToken);
        }
    }

    Out.Detail(deletedNow ? $"{uniqueName}: not yet in the recycle bin; rerun the teardown to purge it" : $"{uniqueName}: nothing to purge");
}

static async Task DeleteEnvironmentAsync(ResourceGroupResource group, string name, CancellationToken cancellationToken)
{
    var stopwatch = Stopwatch.StartNew();
    while (stopwatch.Elapsed < TimeSpan.FromMinutes(60))
    {
        if (!(await group.GetContainerAppManagedEnvironments().ExistsAsync(name, cancellationToken)).Value)
        {
            Out.Detail($"environment {name}: gone");
            return;
        }

        try
        {
            var managedEnvironment = (await group.GetContainerAppManagedEnvironmentAsync(name, cancellationToken)).Value;
            await managedEnvironment.DeleteAsync(WaitUntil.Started, cancellationToken);
        }
        catch (RequestFailedException exception) when (exception.Status is (int)HttpStatusCode.Conflict or (int)HttpStatusCode.NotFound)
        {
        }

        await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
    }

    throw new TimeoutException($"Container Apps environment {name} still exists after 60 minutes; rerun the teardown.");
}

static async Task PurgeVaultAsync(TokenCredential credential, Guid subscription, string name, string location, CancellationToken cancellationToken)
{
    var token = await credential.GetTokenAsync(new TokenRequestContext(["https://management.azure.com/.default"]), cancellationToken);
    using var http = new HttpClient();
    http.DefaultRequestHeaders.Authorization = new("Bearer", token.Token);
    var deleted = $"https://management.azure.com/subscriptions/{subscription}/providers/Microsoft.KeyVault/locations/{location}/deletedVaults/{name}";
    using var read = await http.GetAsync($"{deleted}?api-version=2023-07-01", cancellationToken);
    if (read.StatusCode == HttpStatusCode.NotFound)
    {
        Out.Detail($"Key Vault {name}: not soft-deleted");
        return;
    }

    read.EnsureSuccessStatusCode();
    using var body = JsonDocument.Parse(await read.Content.ReadAsStringAsync(cancellationToken));
    var properties = body.RootElement.GetProperty("properties");
    if (properties.TryGetProperty("purgeProtectionEnabled", out var protection) && protection.ValueKind == JsonValueKind.True)
    {
        Out.Detail($"Key Vault {name}: soft-deleted with purge protection; its name stays reserved until {properties.GetProperty("scheduledPurgeDate").GetString()}");
        return;
    }

    using var purge = await http.PostAsync($"{deleted}/purge?api-version=2023-07-01", null, cancellationToken);
    purge.EnsureSuccessStatusCode();
    Out.Detail($"Key Vault {name}: purge requested, so a later deploy can reuse the name");
}

static class DeploymentState
{
    public static List<string> Find(string environment, Guid subscription, string resourceGroup)
    {
        var home = Environment.GetEnvironmentVariable("ASPIRE_HOME") is { Length: > 0 } configured
            ? configured
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".aspire");
        var root = Path.Combine(home, "deployments");
        var files = new List<string>();
        if (!Directory.Exists(root))
        {
            return files;
        }

        foreach (var directory in Directory.EnumerateDirectories(root))
        {
            var state = Path.Combine(directory, $"{environment}.json");
            string[] pair = [state, $"{state}.migration"];
            if (pair.Any(file => PointsAt(file, subscription, resourceGroup)))
            {
                files.AddRange(pair.Where(File.Exists));
            }
        }

        return files;
    }

    static bool PointsAt(string file, Guid subscription, string resourceGroup)
    {
        if (!File.Exists(file))
        {
            return false;
        }

        try
        {
            var root = JsonNode.Parse(File.ReadAllText(file))?.AsObject();
            var states = new[] { root, Unwrap(root?["CurrentState"]), Unwrap(root?["LegacyState"]) };
            return states.Any(state =>
                string.Equals(Read(state, "ResourceGroup"), resourceGroup, StringComparison.OrdinalIgnoreCase)
                && Guid.TryParse(Read(state, "SubscriptionId"), out var id) && id == subscription);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Out.Warn($"{file}: unreadable, skipped");
            return false;
        }
    }

    static JsonObject? Unwrap(JsonNode? node) => node switch
    {
        JsonObject state => state,
        JsonValue value when value.TryGetValue<string>(out var json) => JsonNode.Parse(json) as JsonObject,
        _ => null,
    };

    static string? Read(JsonObject? state, string name) =>
        state?[$"Azure:{name}"] is JsonValue flat && flat.TryGetValue<string>(out var value) ? value
        : state?["Azure"]?[name] is JsonValue nested && nested.TryGetValue<string>(out var inner) ? inner
        : null;
}
