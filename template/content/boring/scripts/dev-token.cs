#!/usr/bin/env -S dotnet --
#:package System.CommandLine

// Mints a local development token for the API with chosen module permissions (wraps `dotnet user-jwts`):
// scopes for a user caller, app roles for a service caller. See design-api-pipeline.md.
//
//   dotnet scripts/dev-token.cs -- --scope Orders.Read --scope Orders.Write
//   dotnet scripts/dev-token.cs -- --role Orders.Read.All
//
// STUB (phase 1 skeleton): the real logic arrives in phase 4.
using System.CommandLine;

var scopes = new Option<string[]>("--scope") { Description = "Delegated permission (scp) for a user caller.", AllowMultipleArgumentsPerToken = true };
var roles = new Option<string[]>("--role") { Description = "App role (roles) for a service caller.", AllowMultipleArgumentsPerToken = true };

var root = new RootCommand("Mint a local development token for the API.") { scopes, roles };

root.SetAction(parse =>
{
    var requested = (parse.GetValue(scopes) ?? []).Concat(parse.GetValue(roles) ?? []);
    Console.WriteLine($"dev-token: permissions={string.Join(',', requested)}");
    Console.Error.WriteLine("dev-token.cs is a stub in this version of the template; no token was minted.");
    return 0;
});

return root.Parse(args).Invoke();
