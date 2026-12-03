#!/usr/bin/env -S dotnet --
#:package System.CommandLine
#:package Azure.Identity
#:package Azure.ResourceManager.AppContainers
#:package Azure.ResourceManager.Resources
#:package Microsoft.Graph

// Removes an environment (design-template.md, "teardown.cs"), after `aspire destroy` or instead of it:
//   1. the Entra app registrations, by uniqueName, deleted and purged from the recycle bin so the names can be reused
//      (resource group deletion leaves them behind, S04);
//   2. the container apps and jobs, then the Container Apps environment directly, waiting until it is gone (deleting
//      the resource group alone leaves the environment in ScheduledForDelete holding the VNet, S01/S02/S05);
//   3. the resource group, with the deploy identity and its role assignments;
//   4. the GitHub Environment variables bootstrap set.
// Idempotent: anything already gone is skipped. --what-if prints the plan and changes nothing.
//
//   dotnet scripts/teardown.cs -- --environment dev --subscription <id> [--what-if]
using System.CommandLine;
using System.Diagnostics;
using System.Net;
using System.Text.RegularExpressions;
using Azure;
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
    var appName = "Starter".ToLowerInvariant().Replace('.', '-');   // Identity.ApplicationName in the AppHost
    var resourceGroup = $"rg-{appName}-{env}";
    string[] registrations = [$"{appName}-api-{env}", $"{appName}-docs-{env}"];   // entra.bicep uniqueNames
    var tenantId = parse.GetValue(tenant) ?? await TenantOfAsync(subscriptionId, cancellationToken);
//#if (ci == "github")
    var repo = parse.GetValue(repository);
//#endif

    Out.Step($"Plan for {env} (tenant {tenantId}, subscription {subscriptionId})");
    Out.Detail($"1. delete and purge the Entra app registrations {string.Join(", ", registrations)}");
    Out.Detail($"2. delete the container apps and jobs in {resourceGroup}, then its Container Apps environments");
    Out.Detail($"3. delete the resource group {resourceGroup} (with the deploy identity)");
//#if (ci == "github")
    Out.Detail($"4. delete the deploy variables of GitHub Environment '{env}' in {repo ?? "the current repository"}");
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

        Out.Step($"3. Resource group {resourceGroup}");
        await group.DeleteAsync(WaitUntil.Completed, cancellationToken: cancellationToken);
        Out.Detail("deleted");
    }

//#if (ci == "github")
    repo ??= Shell.Run("gh", ["repo", "view", "--json", "nameWithOwner", "--jq", ".nameWithOwner"]).Trim();
    Out.Step($"4. GitHub Environment '{env}' variables in {repo}");
    foreach (var name in new[] { "AZURE_CLIENT_ID", "AZURE_TENANT_ID", "AZURE_SUBSCRIPTION_ID", "Azure__SubscriptionId", "Azure__TenantId", "Azure__Location", "Azure__ResourceGroup", "Parameters__dev_allowed_ips" })
    {
        try
        {
            Shell.Run("gh", ["variable", "delete", name, "--env", env, "--repo", repo]);
            Out.Detail($"{name} deleted");
        }
        catch (InvalidOperationException exception) when (exception.Message.Contains("404", StringComparison.Ordinal) || exception.Message.Contains("not found", StringComparison.OrdinalIgnoreCase))
        {
            // Already gone.
        }
    }

//#endif
    Out.Step("Done");
    return 0;
});

return await root.Parse(args).InvokeAsync();

/// <summary>Deletes the registration (if present) and purges it from the recycle bin (if there).</summary>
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

    // A just-deleted object can take a moment to show in the recycle bin (Entra replication, S03/S04).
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

/// <summary>
/// A direct delete, repeated until the environment is gone: during deletion it can sit in ScheduledForDelete, and only
/// another direct delete moves it on (S02, S05). A VNet-integrated environment took 29 minutes to go in S16.
/// </summary>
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
            // Still deleting apps it hosted, or already gone; check again.
        }

        await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
    }

    throw new TimeoutException($"Container Apps environment {name} still exists after 60 minutes; rerun the teardown.");
}

/// <summary>The subscription's tenant, from ARM's unauthenticated challenge (see bootstrap.cs).</summary>
static async Task<Guid> TenantOfAsync(Guid subscription, CancellationToken cancellationToken)
{
    using var http = new HttpClient();
    using var response = await http.GetAsync($"https://management.azure.com/subscriptions/{subscription}?api-version=2022-12-01", cancellationToken);
    var match = Regex.Match(response.Headers.WwwAuthenticate.ToString(), @"authorization_uri=""https://[^/]+/(?<tenant>[0-9a-fA-F-]{36})""");
    return response.StatusCode == HttpStatusCode.Unauthorized && match.Success
        ? Guid.Parse(match.Groups["tenant"].Value)
        : throw new InvalidOperationException($"Couldn't resolve the tenant of subscription {subscription}; pass --tenant.");
}

static class Shell
{
    public static string Run(string fileName, IEnumerable<string> arguments)
    {
        var start = new ProcessStartInfo(fileName) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException($"Couldn't start {fileName}.");
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return process.ExitCode == 0
            ? output
            : throw new InvalidOperationException($"{fileName} {string.Join(' ', start.ArgumentList)} failed ({process.ExitCode}): {error.Result.Trim()}");
    }
}

static class Out
{
    public static void Step(string text) => Console.WriteLine($"==> {text}");

    public static void Detail(string text) => Console.WriteLine($"    {text}");
}
