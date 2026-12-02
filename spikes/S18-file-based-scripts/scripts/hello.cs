#!/usr/bin/env -S dotnet --
#:package System.CommandLine
#:package Azure.Identity

// S18 spike: a file-based app script with versionless #:package directives (versions from Directory.Packages.props).
using System.CommandLine;
using System.Reflection;

var whatIf = new Option<bool>("--what-if") { Description = "Print the plan; change nothing." };
var environment = new Option<string>("--environment") { Description = "Target environment.", DefaultValueFactory = _ => "dev" };
var root = new RootCommand("S18 hello script") { whatIf, environment };

root.SetAction(parse =>
{
    Console.WriteLine($"System.CommandLine {Informational(typeof(RootCommand))}");
    Console.WriteLine($"Azure.Identity {Informational(typeof(Azure.Identity.DefaultAzureCredential))}");
    Console.WriteLine($"environment={parse.GetValue(environment)} what-if={parse.GetValue(whatIf)}");
#if SOLUTION_PROPS
    Console.WriteLine("LEAK: solution Directory.Build.props was applied to the script");
#endif
    return 0;
});

return root.Parse(args).Invoke();

static string Informational(Type t) =>
    t.Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";
