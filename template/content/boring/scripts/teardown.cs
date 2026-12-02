#!/usr/bin/env -S dotnet --
#:package System.CommandLine

// Removes what bootstrap created, after `aspire destroy`: Entra app registrations (deleted and purged), container
// apps and jobs, the Container Apps environment, the resource group and the GitHub Environment variables.
// Idempotent; --what-if prints the plan and changes nothing. See design-template.md.
//
//   dotnet scripts/teardown.cs -- --environment dev [--what-if]
//
// STUB (phase 1 skeleton): the real logic arrives in phase 4.
using System.CommandLine;

var environment = new Option<string>("--environment") { Description = "Target environment: dev or prod.", Required = true };
environment.AcceptOnlyFromAmong("dev", "prod");
var whatIf = new Option<bool>("--what-if") { Description = "Print the plan; change nothing." };

var root = new RootCommand("Remove an environment created by bootstrap.cs.") { environment, whatIf };

root.SetAction(parse =>
{
    Console.WriteLine($"teardown: environment={parse.GetValue(environment)} what-if={parse.GetValue(whatIf)}");
    Console.Error.WriteLine("teardown.cs is a stub in this version of the template; nothing was changed.");
    return 0;
});

return root.Parse(args).Invoke();
