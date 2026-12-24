#!/usr/bin/env -S dotnet --
#:package System.CommandLine@3.0.1
#:include shared/Shell.cs
#:include shared/Files.cs

using System.CommandLine;
using System.Text.RegularExpressions;

var solution = new Argument<DirectoryInfo>("solution") { Description = "The solution directory, e.g. template/content/boring." };
var rootNamespace = new Argument<string>("namespace") { Description = "The root namespace, e.g. Starter or Acme.Shop." };
var command = new RootCommand("""
    Breaks each guard rail in turn (architecture rules, analyzers, settings rules), shows that the build or tests fail,
    and restores the tree.
    """) { solution, rootNamespace };
command.SetAction(parse =>
{
    Environment.CurrentDirectory = parse.GetValue(solution)!.FullName;
    Environment.SetEnvironmentVariable("DOTNET_CLI_TELEMETRY_OPTOUT", "1");
    Environment.SetEnvironmentVariable("DOTNET_NOLOGO", "1");
    Checks.Run(parse.GetValue(rootNamespace)!);
});
return command.Parse(args).Invoke();

static class Checks
{
    static string Dotnet(params string[] arguments) => Shell.Capture("dotnet", arguments).Output;

    static void FirstErrors(string output) => Text.Print(Text.Grep(output, " error [A-Z]+[0-9]+")
        .Select(line => Regex.Replace(line, @"^.*(error [A-Z]+[0-9]+: [^\[]*).*", "$1"))
        .Distinct()
        .Order(StringComparer.Ordinal)
        .Take(3));

    static void Restored() =>
        Console.WriteLine($"restored; build exit {Shell.Capture("dotnet", ["build", "-v", "q"]).ExitCode}");

    static void Edit(FileGuard guard, string path, Func<string, string> transform)
    {
        guard.Keep(path);
        Files.Edit(path, transform);
    }

    public static void Run(string ns)
    {
        string ArchitectureTests() => Dotnet("test", "--project", $"tests/{ns}.ArchitectureTests");
        string ContractTests() => Dotnet("test", "--project", $"tests/{ns}.ContractTests");

        Console.WriteLine("### 1. Banned APIs (DateTime.UtcNow, Task.Wait and Task.WaitAll overloads) in a building block");
        using (new FileGuard().Write($"src/BuildingBlocks/{ns}.SharedKernel/Probe.cs",
            $"namespace {ns}.SharedKernel;\ninternal static class Probe {{ public static System.DateTime Now() => System.DateTime.UtcNow; public static void Block(Task task) {{ task.Wait(1); Task.WaitAll(task, task); }} }}\n"))
        {
            FirstErrors(Dotnet("build", $"src/BuildingBlocks/{ns}.SharedKernel"));
        }

        Console.WriteLine("### 2. IsDevelopment() outside a host");
        using (new FileGuard().Write($"src/BuildingBlocks/{ns}.Modularity/Probe.cs",
            $"using Microsoft.Extensions.Hosting;\nnamespace {ns}.Modularity;\ninternal static class Probe {{ public static bool Dev(IHostEnvironment e) => e.IsDevelopment(); }}\n"))
        {
            FirstErrors(Dotnet("build", $"src/BuildingBlocks/{ns}.Modularity"));
        }

        Console.WriteLine("--- IsDevelopment() in a host is allowed");
        using (new FileGuard().Write($"src/Hosts/{ns}.Api/Probe.cs",
            $"namespace {ns}.Api;\ninternal static class Probe {{ public static bool Dev(IHostEnvironment e) => e.IsDevelopment(); }}\n"))
        {
            Text.Show(Dotnet("build", $"src/Hosts/{ns}.Api"), "Build succeeded|error", 2);
        }

        Console.WriteLine("### 3. Logging without [LoggerMessage] (CA1848)");
        using (new FileGuard().Write($"src/BuildingBlocks/{ns}.Modularity/Probe.cs",
            $"using Microsoft.Extensions.Logging;\nnamespace {ns}.Modularity;\ninternal static class Probe {{ public static void Log(ILogger l) => l.LogInformation(\"hello\"); }}\n"))
        {
            FirstErrors(Dotnet("build", $"src/BuildingBlocks/{ns}.Modularity"));
        }

        Console.WriteLine("### 4. A module in the solution but not in the module catalog (rule 19), then referenced, then listed");
        var module = $"src/Modules/Probe/{ns}.Probe";
        var catalog = $"src/Modules/{ns}.Modules";
        var api = $"src/Hosts/{ns}.Api/{ns}.Api.csproj";
        using (var guard = new FileGuard()
            .Keep($"{ns}.slnx", $"{catalog}/{ns}.Modules.csproj", $"{catalog}/ModuleCatalog.cs", api)
            .Create("src/Modules/Probe"))
        {
            Directory.CreateDirectory(module);
            File.WriteAllText($"{module}/{ns}.Probe.csproj", $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <ItemGroup>
                    <FrameworkReference Include="Microsoft.AspNetCore.App" />
                    <ProjectReference Include="../../../BuildingBlocks/{ns}.Modularity/{ns}.Modularity.csproj" />
                  </ItemGroup>
                </Project>

                """.ReplaceLineEndings("\n"));
            File.WriteAllText($"{module}/ProbeModule.cs", $$"""
                using Microsoft.AspNetCore.Routing;
                using Microsoft.Extensions.Hosting;
                using {{ns}}.Messaging;
                using {{ns}}.Modularity;
                namespace {{ns}}.Probe;
                public sealed class ProbeModule : IModule
                {
                    public string Name => "probe";
                    public MessagingDescription Messaging { get; } = new("probe", [], []);
                    public IReadOnlyList<string> Permissions => [];
                    public void AddApi(IHostApplicationBuilder builder) { }
                    public void MapApi(IEndpointRouteBuilder api) { }
                    public void AddWorker(IHostApplicationBuilder builder) { }
                    public void AddMigrations(IHostApplicationBuilder builder) { }
                }
                internal sealed class ProbeService;

                """.ReplaceLineEndings("\n"));
            Shell.Quiet("dotnet", ["sln", $"{ns}.slnx", "add", "--include-references", "false", $"{module}/{ns}.Probe.csproj"]);
            Text.Show(ArchitectureTests(), "failed ModuleProjects|isn't referenced by the module catalog|failed:", 3);

            Console.WriteLine("--- after referencing it from the catalog only");
            Shell.Quiet("dotnet", ["reference", "add", $"{module}/{ns}.Probe.csproj", "--project", $"{catalog}/{ns}.Modules.csproj"]);
            Text.Show(ArchitectureTests(), "failed ModuleCatalog|isn't in ModuleCatalog.All|failed:", 3);

            Console.WriteLine("--- after also listing it in ModuleCatalog.All (registration passes; the probe still has no audit endpoint, rule 12)");
            Edit(guard, $"{catalog}/ModuleCatalog.cs", text => Files.InsertAfter(text, line => line == "    [", $"        new {ns}.Probe.ProbeModule(),"));
            Text.Show(ArchitectureTests(), @"^failed |no GET .../audit|total:|failed:", 4);

            Console.WriteLine("### 5. A public non-entry-point type in a module (rule 6)");
            Files.Edit($"{module}/ProbeModule.cs", text => Files.Replace(text, "internal sealed class ProbeService;", "public sealed class ProbeService;"));
            Text.Show(ArchitectureTests(), "failed ModuleTypes|ProbeService|failed:", 4);

            Console.WriteLine("### 5b. A host referencing a module directly (rule 19)");
            Shell.Quiet("dotnet", ["reference", "add", $"{module}/{ns}.Probe.csproj", "--project", api]);
            Text.Show(ArchitectureTests(), "failed Hosts_ReferenceModuleProjects|references src/Modules/Probe|failed:", 3);
        }

        Restored();

        var orders = $"src/Modules/Orders/{ns}.Orders";
        if (Directory.Exists(orders))
        {
            Console.WriteLine("### 6. EF Core used from the Orders Domain namespace (rule 5)");
            using (new FileGuard().Write($"{orders}/Domain/Probe.cs",
                $"namespace {ns}.Orders.Domain;\ninternal static class Probe {{ public static Microsoft.EntityFrameworkCore.DbContext? Context {{ get; set; }} }}\n"))
            {
                Text.Show(ArchitectureTests(), "failed DomainTypes|Probe|total:|failed:", 4);
            }

            Console.WriteLine("### 7. Endpoints without a permission (rule 8), a create without Idempotency-Key (rule 9), a state change without If-Match (rule 10)");
            using (var guard = new FileGuard())
            {
                Edit(guard, $"{orders}/OrdersModule.cs", text =>
                {
                    var probed = Files.InsertAfter(text, line => line.StartsWith("        GetOrderAuditEndpoint.Map(orders);", StringComparison.Ordinal),
                        "        orders.MapGet(\"/probe\", () => \"no permission\");",
                        "        orders.MapPost(\"/probe\", () => \"no idempotency key\").RequirePermission(OrdersPermissions.Write);",
                        "        orders.MapPost(\"/{id:guid}/probe\", (Guid id) => \"no if-match\").RequirePermission(OrdersPermissions.Write);",
                        "        orders.MapPost(\"/{orderId:guid}/lines\", (Guid orderId) => \"key alone\").RequireIdempotencyKey().RequirePermission(OrdersPermissions.Write);");
                    foreach (var import in new[] { $"using {ns}.Modularity;", $"using {ns}.Modularity.Idempotency;" })
                    {
                        if (!Text.Lines(probed).Contains(import))
                        {
                            probed = $"{import}{Files.NewLine(probed)}{probed}";
                        }
                    }
                    return probed;
                });
                var failures = ArchitectureTests();
                if (!failures.Contains("/{orderId:guid}/lines changes an existing resource without .RequireIfMatch()"))
                {
                    throw new InvalidOperationException("Expected the nested POST to require the parent's If-Match header.");
                }
                Text.Show(failures, @"^failed (Endpoints_|CreateEndpoints|StateChanges)|declares no permission|without \.Require|total:|failed:", 10);
            }

            Console.WriteLine("### 7b. An audit endpoint without a user role (rule 12), then a user role the module doesn't declare (rule 12a)");
            var audit = $"{orders}/Features/GetOrderAudit/GetOrderAuditEndpoint.cs";
            using (var guard = new FileGuard())
            {
                Edit(guard, audit, text => Files.Replace(text,
                    ".RequirePermission(OrdersPermissions.AuditRead, OrdersRoles.Auditor)", ".RequirePermission(OrdersPermissions.AuditRead)"));
                Text.Show(ArchitectureTests(), "^failed Modules_ExposeAnAuditEndpoint|requires no user role|failed:", 3);

                Console.WriteLine("--- with an undeclared role");
                Edit(guard, audit, text => Files.Replace(text,
                    ".RequirePermission(OrdersPermissions.AuditRead)", ".RequirePermission(OrdersPermissions.AuditRead, \"Orders.Probe\")"));
                Text.Show(ArchitectureTests(), "^failed UserRoles_|doesn't list in IModule.UserRoles|failed:", 3);
            }

            Console.WriteLine("### 8. An integration event handler with no subscription declaring it (rule 13)");
            using (var guard = new FileGuard())
            {
                Edit(guard, $"{orders}/OrdersModule.cs", text => Files.Replace(text,
                    "Consumers: [IntegrationEventConsumer.For<OrderPlacedV1, OrderPlacedConsumer, OrdersDbContext>()]", "Consumers: []"));
                Text.Show(ArchitectureTests(), "failed MessagingDeclarations|without a handler|failed:", 3);
            }

            Console.WriteLine("### 9. An options class without ValidateOnStart (rule 15)");
            using (var guard = new FileGuard())
            {
                Edit(guard, $"{orders}/OrdersModule.cs", text => Files.ReplaceLines(text,
                    line => line.Contains("AddOptionsWithValidateOnStart<OrdersOptions, OrdersOptionsValidator>()", StringComparison.Ordinal),
                    _ =>
                    [
                        "        builder.Services.AddSingleton<Microsoft.Extensions.Options.IValidateOptions<OrdersOptions>, OrdersOptionsValidator>();",
                        "        builder.Services.AddOptions<OrdersOptions>()",
                    ]));
                Text.Show(ArchitectureTests(), "failed OptionsClasses|not validated on start|failed:", 3);
            }

            Console.WriteLine("### 10. A feature flag past its RemoveBy date (rule 16)");
            using (var guard = new FileGuard())
            {
                Edit(guard, $"{orders}/OrdersFeatures.cs", text => Files.ReplacePattern(text, "RemoveBy = \"[0-9-]*\"", "RemoveBy = \"2020-01-31\""));
                Text.Show(ArchitectureTests(), "failed FeatureFlags|due for removal|failed:", 3);
            }

            Restored();
        }

        Console.WriteLine("### 11. A shared setting also set in a host's appsettings (shared vs host keys)");
        using (new FileGuard().Write($"src/Hosts/{ns}.Worker/appsettings.Dev.json", "{\n  \"AzureMonitor\": { \"SamplingRatio\": 0.5 }\n}\n"))
        {
            Text.Show(ArchitectureTests(), "failed SharedSettings_|AzureMonitor:SamplingRatio is in|failed:", 3);
        }

        var apiProd = $"src/Hosts/{ns}.Api/appsettings.Prod.json";
        using (var guard = new FileGuard())
        {
            Console.WriteLine("### 12. A runtime setting in appsettings.Prod.json (runtime settings come only from App Configuration in Azure)");
            guard.Write(apiProd, "{\n  \"Runtime\": { \"Probe\": { \"Limit\": 5 } }\n}\n");
            Text.Show(ArchitectureTests(), "failed RuntimeSettings_|sets Runtime:Probe:Limit|failed:", 3);

            Console.WriteLine("### 13. An invalid value in appsettings.Prod.json (Api/Prod startup test)");
            guard.Write(apiProd, "{\n  \"Api\": { \"RequestTimeout\": \"00:10:00\" }\n}\n");
            Text.Show(ArchitectureTests(), "failed Host_AzureEnvironmentSettings|RequestTimeout|failed:", 3);
        }

        Console.WriteLine("### 14. A runtime options class read through IOptions<T> and never registered with AddRuntimeOptions");
        using (new FileGuard().Write($"src/BuildingBlocks/{ns}.Modularity/Probe.cs", $$"""
            using Microsoft.Extensions.Options;
            namespace {{ns}}.Modularity;
            internal sealed class ProbeRuntimeOptions { public int Limit { get; set; } }
            internal sealed class ProbeReader(IOptions<ProbeRuntimeOptions> options) { public int Limit => options.Value.Limit; }

            """.ReplaceLineEndings("\n")))
        {
            Text.Show(ArchitectureTests(), "failed RuntimeOptions_|ProbeRuntimeOptions is not registered|takes IOptions|failed:", 4);
        }

        Restored();

        Console.WriteLine("### 15. An API change without updating openapi/v1.json (OpenAPI drift)");
        using (var guard = new FileGuard())
        {
            Edit(guard, "openapi/v1.json", text => Files.Replace(text, "\"version\": \"1.0.0\"", "\"version\": \"0.9.0\"", firstOnly: true));
            var drift = Shell.Capture("dotnet", ["test", "--project", $"tests/{ns}.ContractTests"], new Dictionary<string, string> { ["CI"] = "true" }).Output;
            Text.Show(drift, "failed OpenApi|differs from the committed|failed:", 3);
        }

        if (Directory.Exists("src/Modules/Orders"))
        {
            Console.WriteLine("### 16. A breaking change to a published integration event (a property removed)");
            using (var guard = new FileGuard())
            {
                Edit(guard, $"src/Modules/Orders/{ns}.Orders.Contracts/IntegrationEvents/OrderPlacedV1.cs", text => Files.Replace(text,
                    "decimal Total,", "[property: System.Text.Json.Serialization.JsonIgnore] decimal Total,"));
                Text.Show(ContractTests(), "failed Schemas_|total was removed|failed:", 4);

                Console.WriteLine("--- the snapshot update refuses it too");
                var update = Shell.Capture("dotnet", ["test", "--project", $"tests/{ns}.ContractTests"], new Dictionary<string, string> { ["UPDATE_SNAPSHOTS"] = "1" }).Output;
                Text.Print(Text.Grep(update, "Not updating").Take(1).Select(line => line.Length > 160 ? line[..160] : line));
            }

            Shell.Quiet("git", ["checkout", "--", "contracts"]);
            Restored();
        }

        Console.WriteLine("### 17. A meter outside the root namespace (rule 18, names)");
        using (new FileGuard().Write($"src/BuildingBlocks/{ns}.Messaging/Probe.cs",
            $"namespace {ns}.Messaging;\ninternal static class Probe {{ internal static readonly System.Diagnostics.Metrics.Meter Meter = new(\"Probe.Metrics\"); }}\n"))
        {
            Text.Show(ArchitectureTests(), "failed TelemetryNames_|Probe.Metrics|failed:", 3);
        }

        Restored();

        if (Directory.Exists("src/Modules/Orders"))
        {
            Console.WriteLine("### 18. A high-cardinality metric tag (rule 18, tags: an outbox row ID on starter.outbox.relayed)");
            using (var guard = new FileGuard())
            {
                Edit(guard, $"src/BuildingBlocks/{ns}.Messaging/OutboxRelay.cs", text => Files.Replace(text,
                    "{ \"module\", module }, { \"subject\", subject.Key }",
                    "{ \"module\", module }, { \"subject\", subject.Key }, { \"message.id\", subject.First().Id.ToString() }"));
                Text.Show(Dotnet("test", "--project", $"tests/Modules/Orders/{ns}.Orders.IntegrationTests"), "rule 18|message.id|failed:", 3);
            }

            Restored();
        }

        Console.WriteLine("### 19. A pre-authorized client with a scope no module declares (aspire publish fails)");
        var output = Directory.CreateTempSubdirectory("negative-publish");
        try
        {
            var publish = Shell.Capture("dotnet", ["aspire", "publish", "--environment", "prod", "--output-path", output.FullName, "--non-interactive"],
                new Dictionary<string, string>
                {
                    ["Entra__Environments__Prod__PreAuthorizedClients__0__AppId"] = "11111111-2222-3333-4444-555555555555",
                    ["Entra__Environments__Prod__PreAuthorizedClients__0__Scopes__0"] = "Probe.Read",
                }).Output;
            Text.Print(Regex.Matches(publish, "Entra:Environments:Prod:PreAuthorizedClients entry [^(\n]*").Take(1).Select(match => match.Value));
        }
        finally
        {
            output.Delete(recursive: true);
        }
    }
}
