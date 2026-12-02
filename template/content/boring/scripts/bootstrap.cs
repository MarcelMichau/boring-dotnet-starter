#!/usr/bin/env -S dotnet --
#:package System.CommandLine

// One-time Azure (and GitHub) setup per environment: resource group, deploy identity with a GitHub OIDC federated
// credential, constrained RBAC, Microsoft Graph app role, GitHub Environment variables. Idempotent; --what-if
// prints the plan and changes nothing. See design-template.md.
//
//   dotnet scripts/bootstrap.cs -- --environment dev --subscription <id> --location <region> [--what-if]
//
// STUB (phase 1 skeleton): the real logic arrives in phase 4.
using System.CommandLine;

var environment = new Option<string>("--environment") { Description = "Target environment: dev or prod.", Required = true };
environment.AcceptOnlyFromAmong("dev", "prod");
var subscription = new Option<string?>("--subscription") { Description = "Azure subscription ID." };
var location = new Option<string?>("--location") { Description = "Azure region, e.g. westeurope." };
var whatIf = new Option<bool>("--what-if") { Description = "Print the plan; change nothing." };
//#if (ci == "github")
var prodReviewers = new Option<string[]>("--prod-reviewers") { Description = "GitHub users or teams required to approve prod deploys.", AllowMultipleArgumentsPerToken = true };
//#endif

var root = new RootCommand("One-time Azure and GitHub setup for an environment.")
{
    environment, subscription, location, whatIf,
//#if (ci == "github")
    prodReviewers,
//#endif
};

root.SetAction(parse =>
{
    Console.WriteLine($"bootstrap: environment={parse.GetValue(environment)} what-if={parse.GetValue(whatIf)}");
    Console.Error.WriteLine("bootstrap.cs is a stub in this version of the template; nothing was changed.");
    return 0;
});

return root.Parse(args).Invoke();
