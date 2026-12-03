#!/usr/bin/env -S dotnet --
#:package System.CommandLine

// Mints a local development token for the API with chosen module permissions (wraps `dotnet user-jwts`):
// scopes for a user caller, app roles for a service caller, the same claims Entra puts in v2 access tokens
// (design-api-pipeline.md). The token goes to stdout, so it can be captured:
//
//   dotnet scripts/dev-token.cs -- --scope Orders.Read --scope Orders.Write
//   dotnet scripts/dev-token.cs -- --role Orders.Read.All
//   TOKEN=$(dotnet scripts/dev-token.cs -- --scope Orders.Read)
//
// The API trusts these tokens only in the Development environment (aspire run). The signing key lives in the API
// project's user secrets. appsettings.Development.json already holds the issuer and audience, so user-jwts writes its
// settings to a throwaway file instead of rewriting (and reformatting) that file.
using System.CommandLine;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

var scopes = new Option<string[]>("--scope") { Description = "Delegated permission (scp) for a user caller, e.g. Orders.Read. Repeat for more.", AllowMultipleArgumentsPerToken = true };
var roles = new Option<string[]>("--role") { Description = "App role (roles) for a service caller: a permission plus .All, e.g. Orders.Read.All. Repeat for more.", AllowMultipleArgumentsPerToken = true };
var name = new Option<string>("--name") { Description = "The caller's name; its object ID (oid) is derived from it, so the same name is the same actor in the audit trail.", DefaultValueFactory = _ => "dev-user" };
var validFor = new Option<string>("--valid-for") { Description = "Lifetime, e.g. 8h or 7d.", DefaultValueFactory = _ => "7d" };
var whatIf = new Option<bool>("--what-if") { Description = "Print the dotnet user-jwts command; mint nothing." };

var root = new RootCommand("Mint a local development token for the API.") { scopes, roles, name, validFor, whatIf };
root.Validators.Add(result =>
{
    var requestedScopes = result.GetValue(scopes) ?? [];
    var requestedRoles = result.GetValue(roles) ?? [];
    if (requestedScopes.Length == 0 && requestedRoles.Length == 0)
    {
        result.AddError("Give at least one --scope (a user) or --role (a service).");
    }
    else if (requestedScopes.Length > 0 && requestedRoles.Length > 0)
    {
        result.AddError("A token is a user's (--scope) or a service's (--role), not both.");
    }

    foreach (var permission in requestedScopes.Concat(requestedRoles).Where(permission => !Permission.Format().IsMatch(permission)))
    {
        result.AddError($"'{permission}' isn't a permission: use <Module>.<Name>, e.g. Orders.Read.");
    }

    foreach (var role in requestedRoles.Where(role => !role.EndsWith(".All", StringComparison.Ordinal)))
    {
        result.AddError($"App roles are a permission plus .All: use --role {role}.All.");
    }
});

root.SetAction(parse =>
{
    var repository = Repository.Root();
    var apiProject = Directory.EnumerateFiles(Path.Combine(repository, "src", "Hosts"), "*.Api.csproj", SearchOption.AllDirectories).Single();
    var audience = Repository.DevelopmentAudience(Path.Combine(Path.GetDirectoryName(apiProject)!, "appsettings.Development.json"));
    var callerName = parse.GetValue(name)!;
    var requestedScopes = parse.GetValue(scopes) ?? [];
    var requestedRoles = parse.GetValue(roles) ?? [];

    // Entra's v2 claims: scp is one space-separated claim; app roles are a list (user-jwts writes them as "role",
    // which Microsoft.Identity.Web reads like "roles").
    List<string> arguments = ["user-jwts", "create", "--project", apiProject, "--audience", audience, "--name", callerName,
        "--claim", $"oid={Permission.ObjectIdFor(callerName)}", "--valid-for", parse.GetValue(validFor)!, "--output", "token"];
    if (requestedScopes.Length > 0)
    {
        arguments.AddRange(["--claim", $"scp={string.Join(' ', requestedScopes)}"]);
    }

    foreach (var role in requestedRoles)
    {
        arguments.AddRange(["--role", role]);
    }

    if (parse.GetValue(whatIf))
    {
        Console.WriteLine($"dotnet {string.Join(' ', arguments.Select(Quote))} --appsettings-file <temporary file>");
        return 0;
    }

    // user-jwts accepts only an existing .json file.
    var settings = Path.Combine(Path.GetTempPath(), $"dev-token-{Guid.NewGuid():N}.json");
    try
    {
        File.WriteAllText(settings, "{}");
        arguments.AddRange(["--appsettings-file", settings]);
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true };
        arguments.ForEach(start.ArgumentList.Add);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd().Trim();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0 || output.Length == 0)
        {
            Console.Error.WriteLine($"dotnet user-jwts failed ({process.ExitCode}): {error}{output}");
            return 1;
        }

        Console.WriteLine(output);
        Console.Error.WriteLine($"Token for {callerName} ({(requestedScopes.Length > 0 ? "user, scp" : "service, roles")}: " +
            $"{string.Join(' ', requestedScopes.Concat(requestedRoles))}). Send it as: Authorization: Bearer <token>");
        return 0;
    }
    finally
    {
        File.Delete(settings);
    }
});

return root.Parse(args).Invoke();

static string Quote(string argument) => argument.Contains(' ', StringComparison.Ordinal) ? $"\"{argument}\"" : argument;

static partial class Permission
{
    [GeneratedRegex(@"^[A-Z][A-Za-z0-9]*(\.[A-Z][A-Za-z0-9]*)+$")]
    public static partial Regex Format();

    /// <summary>A stable GUID per name (name-based, like a v5 UUID), so a dev caller keeps one identity across tokens.</summary>
    public static Guid ObjectIdFor(string name)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"dev-token:{name}"));
        hash[6] = (byte)((hash[6] & 0x0F) | 0x50);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        return new Guid(hash.AsSpan(0, 16), bigEndian: true);
    }
}

static class Repository
{
    /// <summary>The folder holding the solution (.slnx), found from this script's folder or the current one.</summary>
    public static string Root()
    {
        var start = AppContext.GetData("EntryPointFileDirectoryPath") as string ?? Environment.CurrentDirectory;
        for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
        {
            if (directory.EnumerateFiles("*.slnx").Any())
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException($"No .slnx found above {start}; run the script from the repository.");
    }

    /// <summary>The audience the API trusts in Development (Authentication:Schemes:Bearer:ValidAudiences[0]).</summary>
    public static string DevelopmentAudience(string settingsFile)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(settingsFile), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        return document.RootElement.GetProperty("Authentication").GetProperty("Schemes").GetProperty("Bearer").GetProperty("ValidAudiences")[0].GetString()
            ?? throw new InvalidOperationException($"{settingsFile} has no Authentication:Schemes:Bearer:ValidAudiences.");
    }
}
