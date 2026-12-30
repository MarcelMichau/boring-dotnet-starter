#!/usr/bin/env -S dotnet --
#:package System.CommandLine@3.0.1
#:include shared/Shell.cs
#:include shared/Files.cs
#:include shared/InventoryTutorial.cs
#:include shared/VerificationCases.cs

using System.CommandLine;
using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

var names = VerificationCases.All.Select(c => c.Name).ToArray();
var cases = new Argument<string[]>("case")
{
    Description = $"Cases to verify. Default: all of them ({string.Join(", ", names)}).",
    Arity = ArgumentArity.ZeroOrMore,
};
cases.AcceptOnlyFromAmong(names);
var matrixOutput = new Option<FileInfo?>("--matrix-output")
{
    Description = "Append the Template CI matrix to a GitHub Actions output file without running verification.",
};
var command = new RootCommand("""
    Packs, installs and instantiates the boring template for each case, then builds it with warnings as errors, tests it
    and runs its scripts with --what-if. Works in VERIFY_DIR (default ~/.cache/boring-verify), replacing the last run.
    VERIFY_INFRA=1 adds aspire publish, container images, PSRule and actionlint.
    """) { cases, matrixOutput };
command.Validators.Add(result =>
{
    if (result.GetValue(matrixOutput) is not null && result.GetValue(cases) is { Length: > 0 })
    {
        result.AddError("--matrix-output cannot be combined with case names.");
    }
});
command.SetAction(parse => Verify.Run(parse.GetValue(cases) ?? [], parse.GetValue(matrixOutput)));
return command.Parse(args).Invoke();

sealed class CaseFailure(string message) : Exception(message);

static class Verify
{
    const string Name = "Acme.Shop";

    const string NameSegment = "acme-shop";

    const string ShortName = "contoso-supply-chain";

    const string ShortNameSegment = "contoso-sup";

    static readonly string Repository =
        Path.GetFullPath(Path.Combine((string)AppContext.GetData("EntryPointFileDirectoryPath")!, ".."));

    static string work = "";
    static string version = "";

    public static int Run(string[] selected, FileInfo? matrixOutput)
    {
        var cases = VerificationCases.All;
        try
        {
            VerificationCases.Validate(cases, Path.Combine(Repository, "template", "tests", "Boring.Templates.Tests", "Snapshots"));
        }
        catch (Exception error) when (error is InvalidDataException or IOException or System.Text.Json.JsonException)
        {
            Console.Error.WriteLine($"Invalid verification catalog: {error.Message}");
            return 1;
        }

        if (matrixOutput is not null)
        {
            File.AppendAllText(matrixOutput.FullName, $"matrix={VerificationCases.Matrix()}{Environment.NewLine}");
            return 0;
        }

        if (selected.Length > 0)
        {
            cases = selected.Select(name => VerificationCases.All.Single(c => c.Name == name)).ToArray();
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        work = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Environment.GetEnvironmentVariable("VERIFY_DIR")
            ?? Path.Combine(Environment.GetEnvironmentVariable("XDG_CACHE_HOME") ?? Path.Combine(home, ".cache"), "boring-verify")));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        bool Within(string path, string directory) =>
            path.Equals(directory, comparison) || path.StartsWith(directory + Path.DirectorySeparatorChar, comparison);
        if (work == Path.GetPathRoot(work)
            || work.Equals(Path.TrimEndingDirectorySeparator(home), comparison) || Within(work, Repository))
        {
            Console.WriteLine($"VERIFY_DIR must be a dedicated directory outside the repository (got '{work}')");
            return 2;
        }

        if (Within(Repository, work))
        {
            Console.WriteLine($"VERIFY_DIR must not contain the repository (got '{work}')");
            return 2;
        }

        Environment.SetEnvironmentVariable("DOTNET_CLI_TELEMETRY_OPTOUT", "1");
        Environment.SetEnvironmentVariable("DOTNET_NOLOGO", "1");
        Console.WriteLine($"=== work dir {work} (replacing any previous run)");
        Files.DeleteDirectory(work);
        Directory.CreateDirectory(work);

        Console.WriteLine("=== pack");
        version = $"0.1.0-verify.{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}";
        var packages = Path.Combine(work, "pkg");
        if (Shell.Run("dotnet", ["pack", Path.Combine(Repository, "template", "Boring.Templates.csproj"), "-o", packages, $"-p:PackageVersion={version}", "-v", "q"]) != 0)
        {
            return 1;
        }

        var package = Path.Combine(packages, $"Boring.Templates.{version}.nupkg");
        Console.WriteLine("templates in the package:");
        using (var archive = ZipFile.OpenRead(package))
        {
            Text.Print(archive.Entries.Select(entry => entry.FullName).Where(name => Regex.IsMatch(name, @"template\.config/(template|dotnetcli\.host)\.json")));
        }

        Console.WriteLine("=== install");
        Shell.Quiet("dotnet", ["new", "uninstall", "Boring.Templates"]);
        var (installed, installOutput) = Shell.Capture("dotnet", ["new", "install", package]);
        Text.Print(Text.Grep(installOutput, "Success|boring|error"));
        if (installed != 0)
        {
            return 1;
        }

        var failed = new List<string>();
        foreach (var item in cases)
        {
            try
            {
                RunCase(item);
            }
            catch (CaseFailure failure)
            {
                Console.WriteLine(failure.Message);
                failed.Add(item.Name);
            }
        }

        Console.WriteLine();
        Console.WriteLine("=== uninstall");
        Environment.CurrentDirectory = Repository;
        Text.Print(Text.Grep(Shell.Capture("dotnet", ["new", "uninstall", "Boring.Templates"]).Output, "Success|error"));
        Console.WriteLine(failed.Count == 0 ? $"ALL CASES PASSED ({string.Join(' ', cases.Select(c => c.Name))})" : $"FAILED CASES: {string.Join(' ', failed)}");
        return failed.Count == 0 ? 0 : 1;
    }

    static string Must(string log, string fileName, IEnumerable<string> arguments, Func<string, IEnumerable<string>> excerpt,
        IReadOnlyDictionary<string, string>? environment = null)
    {
        var succeeded = Shell.Log(log, fileName, arguments, environment);
        var output = File.ReadAllText(log);
        return succeeded ? output : throw new CaseFailure(string.Join('\n', excerpt(output)));
    }

    static IEnumerable<string> All(string output) => Text.Lines(output);

    static Func<string, IEnumerable<string>> Tail(int count) => output => Text.Lines(output).TakeLast(count);

    static Func<string, IEnumerable<string>> Errors(string pattern) =>
        output => Text.Grep(output, pattern).Distinct().Order(StringComparer.Ordinal).Take(20);

    static string Summary(IEnumerable<string> lines) =>
        string.Join(' ', lines.Select(line => Regex.Replace(line, " +", " ")));

    static void RunCase(VerificationCase item)
    {
        var name = item.Name;
        var options = item.Arguments();
        var modules = item.Modules;
        var directory = Path.Combine(work, name);
        Console.WriteLine();
        Console.WriteLine($"=== case '{name}': dotnet new boring -n {Name} {string.Join(' ', options)}"
            + (modules.Length > 0 ? $", then boring-module {string.Join(' ', modules.Select(m => m.Name))}" : ""));
        Directory.CreateDirectory(directory);
        Environment.CurrentDirectory = directory;
        if (item.Setup == Setup.CheckRevisions)
        {
            CheckRejectedRevisions();
        }

        var created = Must("new.log", "dotnet", ["new", "boring", "-n", Name, .. options], All);
        Text.Print(Text.Grep(created, "created successfully|Restore succeeded|Post action"));
        Environment.CurrentDirectory = Path.Combine(directory, Name);
        CheckProvenance(item.Switches.Provenance());

        CommitGenerated();
        Console.WriteLine($"--- leftover 'Starter' tokens: {LeftoverTokens(".")}");
        var tracked = Text.Lines(Shell.Capture("git", ["ls-files"]).Output);
        Console.WriteLine($"--- files: {tracked.Length}; workflows files: {tracked.Count(file => file.Contains("Workflows", StringComparison.Ordinal))}");

        if (modules.Length > 0)
        {
            AddModules(item);
        }

        if (item.Setup == Setup.ReplaceExample)
        {
            ReplaceUnappliedExample();
        }

        var build = Must("build.log", "dotnet", ["build", $"{Name}.slnx", "-warnaserror", "-v", "q"], Errors(" error | warning "));
        Console.WriteLine(Summary(Text.Grep(build, @"Warning\(s\)|Error\(s\)")));
        var test = Must("test.log", "dotnet", ["test", "--no-build"], output =>
        {
            var lines = Text.Lines(output).Where(line => !Regex.IsMatch(line, @"^\s+at ")).ToList();
            var startup = lines.FindIndex(line => line.Contains("StartupFailedException", StringComparison.Ordinal));
            return (startup >= 0 ? lines.Skip(startup).Take(61) : []).Concat(lines.TakeLast(30));
        });
        Console.WriteLine(Summary(Text.Grep(test, "total:|succeeded:|failed:").TakeLast(3)));

        if (modules.Length > 0)
        {
            CheckMissingRegistration(modules[0].Name);
        }
        else
        {
            CheckGeneratedOpenApi();
        }

        foreach (var script in Directory.GetFiles("scripts", "*.cs").Order(StringComparer.Ordinal))
        {
            var path = Path.GetRelativePath(".", script).Replace('\\', '/');
            Must("script.log", "dotnet", ["build", path, "-v", "q"], All);
            var traits = new List<string>();
            if (File.ReadLines(script).FirstOrDefault()?.StartsWith("#!", StringComparison.Ordinal) == true)
            {
                traits.Add("shebang");
            }

            if (!OperatingSystem.IsWindows() && File.GetUnixFileMode(script).HasFlag(UnixFileMode.UserExecute))
            {
                traits.Add("executable");
            }

            Console.Write($"{path} ok ({string.Join(", ", traits)}); ");
        }

        Console.WriteLine();
        string[] fake = ["--subscription", "00000000-0000-0000-0000-000000000001", "--tenant", "00000000-0000-0000-0000-000000000002"];
        Must("tools.log", "dotnet", ["scripts/restore-tools.cs"], All);
        var (issuer, issuerOption) = item.Switches.GitHubCi
            ? ("https://token.actions.githubusercontent.com", Array.Empty<string>())
            : ("https://gitlab.com", ["--oidc-issuer", "https://gitlab.com"]);
        var bootstrap = Must("bootstrap.log", "dotnet",
            ["scripts/bootstrap.cs", "--", "--environment", "dev", .. fake, "--location", "westeurope", "--oidc-subject", "repo:acme/shop:environment:dev", .. issuerOption, "--what-if"], All);
        if (!bootstrap.Contains($"for repo:acme/shop:environment:dev from {issuer}", StringComparison.Ordinal))
        {
            throw new CaseFailure($"--- the bootstrap plan lacks the federated credential from {issuer}\n{bootstrap}");
        }

        Text.Print(Text.Grep(bootstrap, "roles the AppHost grants|What-if").Select(line => line.Length > 90 ? line[..90] : line));
        Text.Print(Text.Grep(Must("teardown.log", "dotnet", ["scripts/teardown.cs", "--", "--environment", "prod", .. fake, "--what-if"], All), "What-if"));
        var token = Must("dev-token.log", "dotnet", ["scripts/dev-token.cs", "--", "--role", "Orders.Read.All", "--what-if"], All);
        Console.WriteLine($"dev-token what-if lines: {Text.Grep(token, "user-jwts create").Count()}");

        if (Environment.GetEnvironmentVariable("VERIFY_INFRA") == "1")
        {
            CheckInfrastructure(item.Switches.Workflows);
            if (item.IsSwitchCombination && item.Switches == new Switches())
            {
                CheckShortName(Path.Combine(work, $"{name}-short-name"));
            }
        }
    }

    static void CheckGeneratedOpenApi()
    {
        Must("openapi.log", "dotnet", ["build", $"src/Hosts/{Name}.Api", "-p:CI=false", "-v", "q"], Errors(" error "));
        Must("openapi-add.log", "git", ["add", "openapi"], All);
        if (Shell.Capture("git", ["diff", "--cached", "--name-only", "--", "openapi"]).Output is { Length: > 0 } rewritten)
        {
            throw new CaseFailure($"--- the build rewrote the template's OpenAPI document:\n{rewritten}");
        }

        Console.WriteLine("--- the build leaves the template's OpenAPI document unchanged");
    }

    static void CommitGenerated()
    {
        Shell.Quiet("git", ["init", "-q"]);
        Shell.Quiet("git", ["add", "-A"]);
        Shell.Quiet("git", ["-c", "user.name=verify", "-c", "user.email=verify@example.invalid", "commit", "--no-gpg-sign", "-qm", "generated"]);
    }

    static int LeftoverTokens(string root) =>
        Directory.EnumerateFiles(root, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 })
            .Where(file => !Path.GetRelativePath(root, file).Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj" or ".git"))
            .Count(file =>
            {
                var bytes = File.ReadAllBytes(file);
                return !bytes.AsSpan(0, Math.Min(bytes.Length, 8000)).Contains((byte)0)
                    && bytes.AsSpan().IndexOf("Starter"u8) >= 0;
            });

    static void CheckRejectedRevisions()
    {
        Reject("abc1234", "SourceRevisionId must be a full");
        if (Path.Exists(Path.Combine(Repository, ".git")))
        {
            var tree = Shell.Capture("git", ["-C", Repository, "rev-parse", "HEAD^{tree}"]);
            if (tree.ExitCode != 0)
            {
                throw new CaseFailure(tree.Output);
            }

            Reject(tree.Output.Trim(), "SourceRevisionId must match");
        }

        static void Reject(string revision, string expected)
        {
            var result = Shell.Capture("dotnet", ["pack", Path.Combine(Repository, "template", "Boring.Templates.csproj"),
                "--no-restore", "-o", Path.Combine(work, "rejected"), $"-p:SourceRevisionId={revision}", "-v", "q"]);
            if (result.ExitCode == 0 || !result.Output.Contains(expected, StringComparison.Ordinal))
            {
                throw new CaseFailure($"Expected pack to reject SourceRevisionId={revision}. {result.Output}");
            }
        }
    }

    static string CheckRecord(string file, JsonObject expected)
    {
        var actual = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
        var commit = actual["commit"]?.GetValue<string>() ?? "";
        actual.Remove("commit");
        if (!JsonNode.DeepEquals(actual, expected) || !Regex.IsMatch(commit, "^[0-9a-fA-F]{40}$"))
        {
            actual["commit"] = commit;
            throw new CaseFailure($"--- {file} is {actual.ToJsonString()}, expected {expected.ToJsonString()} and a commit SHA");
        }

        return commit[..7];
    }

    static void CheckProvenance(JsonObject switches)
    {
        var commit = CheckRecord(".boring.json", new JsonObject
        {
            ["package"] = "Boring.Templates", ["template"] = "boring", ["version"] = version, ["name"] = Name, ["switches"] = switches.DeepClone(),
        });
        Console.WriteLine($"--- .boring.json: {version} at {commit}, switches {switches.ToJsonString()}");
    }

    static void AddModules(VerificationCase item)
    {
        var moduleTemplate = Path.GetFullPath(Path.Combine("templates", "module"));
        Shell.Quiet("dotnet", ["new", "uninstall", moduleTemplate]);
        Must("module-install.log", "dotnet", ["new", "install", "./templates/module"], All);
        foreach (var (name, example) in item.Modules)
        {
            var output = Must($"module-{name}.log", "dotnet",
                ["new", "boring-module", "-n", name, .. example ? ["--with-example"] : Array.Empty<string>(), "--allow-scripts", "yes"], All);
            if (output.Contains("added to the solution", StringComparison.Ordinal))
            {
                Console.WriteLine($"--- {name}: catalog references added: {Text.Grep(output, "added to the project").Count()}");
            }

            if (!output.Contains($"new {Name}.{name}.{name}Module(),", StringComparison.Ordinal))
            {
                throw new CaseFailure($"--- {name}: the printed instructions lack the catalog line\n{output}");
            }

            var commit = CheckRecord($"src/Modules/{name}/.boring-module.json", new JsonObject
            {
                ["package"] = "Boring.Templates", ["template"] = "boring-module", ["version"] = version, ["name"] = name,
                ["switches"] = new JsonObject { ["withExample"] = example },
            });
            Console.WriteLine($"--- {name}/.boring-module.json: {version} at {commit}, withExample {example.ToString().ToLowerInvariant()}");
            RegisterModule(name);
        }

        Shell.Quiet("dotnet", ["new", "uninstall", moduleTemplate]);
        if (item.Setup == Setup.BillingConsumer)
        {
            AddBillingConsumer();
        }
        else if (item.Setup == Setup.InventoryTutorial)
        {
            Must("tools.log", "dotnet", ["scripts/restore-tools.cs"], All);
            InventoryTutorial.Apply(Repository);
        }

        Must("module-restore.log", "dotnet", ["restore", $"{Name}.slnx", "-p:RestoreLockedMode=false", "-v", "q"], Tail(20));
        if (item.Setup == Setup.InventoryTutorial)
        {
            Must("stock-migration.log", "dotnet", ["ef", "migrations", "add", "AddStockItems",
                "-p", "src/Modules/Inventory/Acme.Shop.Inventory", "-c", "InventoryDbContext",
                "-o", "Persistence/Migrations"], Tail(20));
        }

        Must("module-build.log", "dotnet", ["build", $"{Name}.slnx", "-p:CI=false", "-v", "q"], Errors(" error "));
        Must("module-contracts.log", "dotnet", ["test", "--project", $"tests/{Name}.ContractTests", "--no-build"], Tail(30),
            new Dictionary<string, string> { ["UPDATE_SNAPSHOTS"] = "1" });
    }

    static void RegisterModule(string module)
    {
        var catalog = $"src/Modules/{Name}.Modules/ModuleCatalog.cs";
        Files.Edit(catalog, text =>
        {
            var anchor = Regex.Match(text, @"IReadOnlyList<IModule> All \{ get; \} =\r?\n    \[\r?\n(?:.*\n)*?(?=    \];\r?\n)", RegexOptions.Multiline);
            return anchor.Success
                ? text.Insert(anchor.Index + anchor.Length, $"        new {Name}.{module}.{module}Module(),{Files.NewLine(text)}")
                : throw new CaseFailure($"{catalog}: ModuleCatalog.All not found");
        });
        Console.WriteLine($"Listed {module} in ModuleCatalog.All");
    }

    static void ReplaceUnappliedExample()
    {
        var project = $"src/Modules/Billing/{Name}.Billing";
        var migrations = $"{project}/Persistence/Migrations";
        Must("ef-tools.log", "dotnet", ["scripts/restore-tools.cs"], Tail(12));
        Must("ef-remove.log", "dotnet", ["ef", "migrations", "remove", "--offline", "-p", project, "-c", "BillingDbContext"], Tail(20));
        if (File.ReadAllText($"{migrations}/BillingDbContextModelSnapshot.cs").Contains("BillingItem"))
        {
            throw new CaseFailure("Removing the unapplied example left the item in the snapshot.");
        }

        Files.Edit($"{project}/Persistence/Configurations/BillingItemConfiguration.cs",
            source => Files.Replace(source, "ToTable(\"Items\")", "ToTable(\"Replacements\")"));
        Must("ef-add.log", "dotnet", ["ef", "migrations", "add", "Replacement", "-p", project, "-c", "BillingDbContext", "-o", "Persistence/Migrations"], Tail(20));
        var replacement = File.ReadAllText(Directory.GetFiles(migrations, "*_Replacement.cs").Single());
        if (!replacement.Contains("CreateTable(") || !replacement.Contains("\"Replacements\"") || replacement.Contains("\"Items\""))
        {
            throw new CaseFailure("Expected a fresh replacement table without a reference to the removed Items table.");
        }

        Must("ef-check.log", "dotnet", ["ef", "migrations", "has-pending-model-changes", "-p", project, "-c", "BillingDbContext"], Tail(20));
        Console.WriteLine("--- removed the unapplied example and scaffolded a replacement for the fresh SQL tests");
    }

    static void AddBillingConsumer()
    {
        var billing = $"src/Modules/Billing/{Name}.Billing";
        var fixture = Path.Combine(Repository, "eng", "fixtures", "orders-modules");
        Must("billing-reference.log", "dotnet",
            ["reference", "add", $"src/Modules/Orders/{Name}.Orders.Contracts/{Name}.Orders.Contracts.csproj", "--project", $"{billing}/{Name}.Billing.csproj"], All);
        Directory.CreateDirectory($"{billing}/IntegrationEvents");
        File.Copy(Path.Combine(fixture, "RecordPlacedOrder.cs"), $"{billing}/IntegrationEvents/RecordPlacedOrder.cs", overwrite: true);
        File.Copy(Path.Combine(fixture, "OrderMessagingTests.Billing.cs"), $"tests/{Name}.SystemTests/OrderMessagingTests.Billing.cs", overwrite: true);
        File.Copy(Path.Combine(fixture, "BillingRates.cs"), $"{billing}/BillingRates.cs");
        Files.Edit($"tests/{Name}.Testing/AuthorizationRouteSamples.cs", source => Files.Replace(source,
            "            _ => null,",
            """
                        "GetBillingRate" => new Dictionary<string, string> { ["countryCode"] = "ZA", ["year"] = "2030", ["station"] = "CPT" },
                        _ => null,
            """.ReplaceLineEndings(Files.NewLine(source))));
        var tests = $"tests/Modules/Billing/{Name}.Billing.IntegrationTests";
        File.Copy(Path.Combine(fixture, "BillingTests.cs"), $"{tests}/BillingTests.cs");
        Files.Edit($"{tests}/BillingApi.cs", source => Files.Replace(
            Files.Replace(source, "public static ApiFactory Api", $"internal static ModuleApiFixture Fixture => s_fixture;{Files.NewLine(source)}    public static ApiFactory Api"),
            "(context.CancellationToken);", "(context.CancellationToken, settings => new BillingFactory(settings));"));
        Files.Edit($"src/Hosts/{Name}.AppHost/appsettings.json", source =>
        {
            var settings = JsonNode.Parse(source)!.AsObject();
            settings["ExternalServices"] = new JsonObject
            {
                ["rates"] = new JsonObject { ["Url"] = "https://rates.example.invalid" },
                ["labels"] = new JsonObject { ["Url"] = "https://labels.example.invalid" },
            };
            return settings.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
        });
        var module = $"{billing}/BillingModule.cs";
        Files.Edit(module, source =>
        {
            source = Files.Replace(source, "sealed class BillingModule", "sealed partial class BillingModule");
            source = Files.InsertAfter(source, line => line.Contains("var module = api.MapGroup("), "        MapRates(module);");
            source = Files.Replace(source, "        AddCore(builder);", "        AddCore(builder);" + Files.NewLine(source) + "        AddRates(builder);", firstOnly: true);
            const string declaration = "Subscriptions: []";
            if (Regex.Count(source, Regex.Escape(declaration)) != 1)
            {
                throw new CaseFailure($"Expected exactly one empty subscription declaration in {module}");
            }

            var newline = Files.NewLine(source);
            return string.Join(newline, $"using {Name}.Billing.IntegrationEvents;", $"using {Name}.Orders.Contracts;", $"using {Name}.Orders.Contracts.IntegrationEvents;", "")
                + source.Replace(declaration, string.Join(newline,
                    "Subscriptions:",
                    "        [",
                    "            new SubscriptionDescription(Topic: OrdersTopic.Name, Name: BillingTopic.Name,",
                    "                Consumers: [IntegrationEventConsumer.For<OrderPlacedV1, RecordPlacedOrder, BillingDbContext>()]),",
                    "        ]"));
        });
    }

    static void CheckMissingRegistration(string name)
    {
        var catalog = $"src/Modules/{Name}.Modules/ModuleCatalog.cs";
        var module = $"{Name}.{name}.{name}Module";
        var probe = $"new {module}(),";
        using (new FileGuard().Keep(catalog))
        {
            var lines = File.ReadAllText(catalog).Split('\n');
            if (lines.Count(line => line.Contains(probe, StringComparison.Ordinal)) != 1)
            {
                throw new CaseFailure($"--- expected exactly one '{probe}' in {catalog}");
            }

            File.WriteAllText(catalog, string.Join('\n', lines.Where(line => !line.Contains(probe, StringComparison.Ordinal))));
            var failed = !Shell.Log("missing.log", "dotnet",
                ["test", "--project", $"tests/{Name}.ArchitectureTests", "--", "--filter", "FullyQualifiedName~ModuleCatalog_ListsEveryModule_ExactlyOnce"]);
            var output = File.ReadAllText("missing.log");
            if (!failed)
            {
                throw new CaseFailure($"--- removing '{probe}' did not fail the module catalog test");
            }

            var diagnostic = Text.Lines(output).Where(line => line.Contains($"- {module} isn't in ModuleCatalog.All.", StringComparison.Ordinal)).ToList();
            if (diagnostic.Count == 0)
            {
                throw new CaseFailure($"--- expected the missing registration diagnostic for {module}\n{output}");
            }

            Text.Print(diagnostic);
        }

        Must("missing-rebuild.log", "dotnet", ["build", $"{Name}.slnx", "-v", "q"], Tail(20));
    }

    static void CheckSqlOwner(string root)
    {
        var owners = Directory.GetFiles(root, "*.bicep", SearchOption.AllDirectories)
            .Where(file => File.ReadAllText(file).Contains("db_owner", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (owners.Count != 1)
        {
            throw new CaseFailure(owners.Count == 0
                ? $"--- cannot find a db_owner grant under {root}"
                : $"--- multiple db_owner modules under {root}: {string.Join(' ', owners)}");
        }

        var path = $"'{Path.GetRelativePath(root, owners[0]).Replace('\\', '/')}'";
        var (references, migrations, selected) = (0, 0, false);
        foreach (var fields in File.ReadLines(Path.Combine(root, "main.bicep"))
            .Select(line => line.TrimEnd('\r').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))
        {
            if (fields is ["module", _, var source, ..])
            {
                selected = source == path;
                references += selected ? 1 : 0;
            }
            else if (fields is ["module", ..])
            {
                selected = false;
            }

            if (selected && fields is ["principalId:", "migrations_identity.outputs.principalId", ..])
            {
                migrations++;
            }
        }

        if (references != 1 || migrations != 1)
        {
            throw new CaseFailure($"--- cannot verify that {owners[0]} is bound only to the migrations identity in {root}/main.bicep");
        }
    }

    static void CheckExternalReferences(string root)
    {
        var hasRates = File.Exists($"src/Modules/Billing/{Name}.Billing/BillingRates.cs");
        var main = File.ReadAllText(Path.Combine(root, "main.bicep"));
        var expected = hasRates ? new[] { "api", "refresh-rates" } : [];
        var grants = Directory.GetDirectories(root, "*-roles-kv")
            .Select(path => Path.GetFileName(path)[..^"-roles-kv".Length]).Order(StringComparer.Ordinal);
        if (!grants.SequenceEqual(expected))
        {
            throw new CaseFailure($"Unexpected Key Vault grants in {root}: {string.Join(", ", grants)}");
        }

        foreach (var path in Directory.EnumerateFiles(root, "*.bicep", SearchOption.AllDirectories))
        {
            var resource = Path.GetFileNameWithoutExtension(path);
            var bicep = File.ReadAllText(path);
            var caller = expected.Contains(resource);
            if (bicep.Contains("services__rates__https__0") != caller
                || bicep.Contains("services__labels__https__0") != (hasRates && resource == "api")
                || bicep.Contains("ConnectionStrings__kv") != caller
                || bicep.Contains("ExternalSecrets__Enabled") != caller)
            {
                throw new CaseFailure($"Unexpected external wiring in {path}");
            }
        }

        foreach (var name in expected)
        {
            var symbol = name.Replace('-', '_');
            if (!Regex.IsMatch(main, $@"module {symbol}_roles_kv [^}}]+principalId: {symbol}_identity\.outputs\.principalId"))
            {
                throw new CaseFailure($"Missing Key Vault role for {name} in {root}");
            }
        }
    }

    const string Scheduler = "Microsoft.DurableTask/schedulers";

    static readonly string[] GloballyUniqueTypes =
    [
        "Microsoft.KeyVault/vaults", "Microsoft.ServiceBus/namespaces", "Microsoft.Sql/servers", "Microsoft.AppConfiguration/configurationStores",
        "Microsoft.Storage/storageAccounts", "Microsoft.ContainerRegistry/registries", Scheduler,
    ];

    static void CheckAzureNames(string root, string environment, string segment, bool workflows)
    {
        const RegexOptions Blocks = RegexOptions.Multiline | RegexOptions.Singleline;
        const string Declaration = @"^resource \w+ '(?<type>[^@']+)@[^']+' ";
        var main = File.ReadAllText(Path.Combine(root, "main.bicep"));
        var workflowsModule = Regex.Match(main, @"^module \w+ 'workflows/workflows\.bicep' = \{(?<body>.*?)^\}", Blocks).Groups["body"].Value;
        string Parameter(string name) =>
            Regex.Match(workflowsModule, $@"^\s+{name}: '(?<value>[^']*)'\r?$", RegexOptions.Multiline).Groups["value"].Value;

        var names = new List<(string Type, string Prefix, string Length)>();
        var schedulerEndpoint = false;
        foreach (var file in Directory.GetFiles(root, "*.bicep", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            var tracked = Regex.Matches(text, Declaration + @"(?!existing\b)", RegexOptions.Multiline)
                .Count(declaration => GloballyUniqueTypes.Contains(declaration.Groups["type"].Value));
            var declarations = Regex.Matches(text, Declaration + @"= (?:if \([^\r\n]+?\) )?\{(?<body>.*?)^\}", Blocks)
                .Select(declaration => (Type: declaration.Groups["type"].Value,
                    Name: Regex.Match(declaration.Groups["body"].Value, @"^  name: (?<name>[^\r\n]+)", RegexOptions.Multiline).Groups["name"].Value))
                .ToList();
            var unique = declarations.Where(declaration => GloballyUniqueTypes.Contains(declaration.Type)).ToList();
            if (unique.Count != tracked)
            {
                throw new CaseFailure($"--- {file} declares a globally unique resource in a form the naming check can't read");
            }

            foreach (var (type, name) in unique)
            {
                var suffixed = Regex.Match(name, @"^'(?<prefix>[^'$]+)\$\{take\(uniqueString\(resourceGroup\(\)\.id\), (?<length>[0-9]+)\)\}'$");
                if (suffixed.Success)
                {
                    names.Add((type, suffixed.Groups["prefix"].Value, suffixed.Groups["length"].Value));
                }
                else if (type == Scheduler && name == "'${schedulerNamePrefix}${take(uniqueString(resourceGroup().id), int(schedulerSuffixLength))}'")
                {
                    var (prefix, length) = (Parameter("schedulerNamePrefix"), Parameter("schedulerSuffixLength"));
                    names.Add(prefix.Length > 0 && length.Length > 0
                        ? (type, prefix, length)
                        : throw new CaseFailure($"--- {root}/main.bicep doesn't pass the scheduler's name prefix and suffix length to workflows.bicep"));
                    schedulerEndpoint = declarations.Contains(("Microsoft.Network/privateEndpoints", "privateEndpointName"));
                }
                else
                {
                    throw new CaseFailure($"--- {type} in {file} isn't named with the resource-group suffix: {name}");
                }
            }
        }

        var expected = GloballyUniqueTypes.Where(type => workflows || type != Scheduler).Order(StringComparer.Ordinal).ToArray();
        var declared = names.Select(name => name.Type).Distinct().Order(StringComparer.Ordinal).ToArray();
        if (!declared.SequenceEqual(expected))
        {
            throw new CaseFailure($"--- {root} declares the globally unique types {string.Join(", ", declared)}; expected {string.Join(", ", expected)}");
        }

        if (workflows && (!schedulerEndpoint || Parameter("privateEndpointName") != $"pep-{segment}-{environment}-workflows"))
        {
            throw new CaseFailure($"--- {root} doesn't declare the scheduler's private endpoint as pep-{segment}-{environment}-workflows");
        }

        var hyphenless = segment.Replace("-", "", StringComparison.Ordinal);
        var misnamed = names
            .Where(name => !Regex.IsMatch(name.Prefix, $"^[a-z]+(-{Regex.Escape(segment)}-{environment}-|{Regex.Escape(hyphenless)}{environment})$"))
            .Select(name => name.Prefix)
            .ToArray();
        var lengths = names.Select(name => name.Length).Distinct().ToArray();
        if (misnamed.Length > 0 || lengths is not [var only] || !int.TryParse(only, out var suffix) || suffix < 1)
        {
            throw new CaseFailure($"--- globally unique names in {root} don't share '{segment}' and one non-zero suffix length: "
                + string.Join(", ", names.Select(name => $"{name.Prefix}+{name.Length}")));
        }

        Console.WriteLine($"--- {environment}: {names.Count} globally unique names use '{segment}' and a {suffix}-character suffix"
            + (workflows ? ", the scheduler and its private endpoint included" : ""));
    }

    static Dictionary<string, string> PublishAndCheck(string segment, bool workflows)
    {
        var client = Directory.Exists("src/Modules/Orders")
            ? new Dictionary<string, string>
            {
                ["Entra__Environments__Prod__PreAuthorizedClients__0__AppId"] = "11111111-2222-3333-4444-555555555555",
                ["Entra__Environments__Prod__PreAuthorizedClients__0__Scopes__0"] = "Orders.Read",
            }
            : [];
        foreach (var environment in new[] { "dev", "prod" })
        {
            Must($"publish-{environment}.log", "dotnet",
                ["aspire", "publish", "--environment", environment, "--output-path", $"artifacts/publish/{environment}", "--non-interactive"],
                Tail(20), environment == "prod" ? client : null);
            CheckSqlOwner($"artifacts/publish/{environment}");
            CheckExternalReferences($"artifacts/publish/{environment}");
            CheckAzureNames($"artifacts/publish/{environment}", environment, segment, workflows);
        }

        return client;
    }

    static void CheckShortName(string directory)
    {
        Console.WriteLine($"--- dotnet new boring -n {Name} --azure-short-name {ShortName}, then aspire publish");
        Directory.CreateDirectory(directory);
        Environment.CurrentDirectory = directory;
        Must("new.log", "dotnet", ["new", "boring", "-n", Name, "--azure-short-name", ShortName], All);
        Environment.CurrentDirectory = Path.Combine(directory, Name);
        CommitGenerated();
        Must("tools.log", "dotnet", ["scripts/restore-tools.cs"], All);
        PublishAndCheck(ShortNameSegment, workflows: new Switches().Workflows);
    }

    static void CheckInfrastructure(bool workflows)
    {
        var client = PublishAndCheck(NameSegment, workflows);
        if (client.Count > 0)
        {
            Console.WriteLine(File.ReadAllText("artifacts/publish/prod/main.bicep")
                    .Contains("\"appId\":\"11111111-2222-3333-4444-555555555555\",\"scopes\":[\"Orders.Read\"]", StringComparison.Ordinal)
                ? "--- prod pre-authorizes the configured client for Orders.Read"
                : throw new CaseFailure("--- prod has no pre-authorized client"));
        }

        foreach (var host in new[] { "Api", "Worker", "MigrationService" })
        {
            Must($"image-{host}.log", "dotnet",
                ["publish", $"src/Hosts/{Name}.{host}", "--os", "linux", "--arch", "x64", "-c", "Release", "-t:PublishContainer",
                    $"-p:ContainerArchiveOutputPath={Path.GetFullPath($"artifacts/images/{host}.tar.gz")}"],
                Errors("error"), new Dictionary<string, string> { ["CI"] = "true" });
        }

        Console.WriteLine("--- linux-x64 images built in locked mode (Api, Worker, MigrationService)");
        if (File.Exists(".ps-rule/analyse.ps1"))
        {
            foreach (var environment in new[] { "dev", "prod" })
            {
                var output = Must($"psrule-{environment}.log", "pwsh",
                    ["-NoProfile", "-File", ".ps-rule/analyse.ps1", "-Environment", environment, "-PublishPath", $"artifacts/publish/{environment}", "-SarifPath", $"artifacts/ps-rule/{environment}.sarif"],
                    output => Text.Grep(output, "FAIL|Fail|error").Take(20));
                Console.Write($"PSRule {environment} passed ({Regex.Match(output, "Analysing [0-9]+ resources").Value}); ");
            }

            Console.WriteLine();
        }
        else
        {
            Console.WriteLine("--- aspire publish dev and prod ok (no PSRule config with --ci none)");
        }

        if (Directory.Exists(".github/workflows"))
        {
            if (Shell.OnPath("actionlint"))
            {
                Must("actionlint.log", "actionlint", [], All);
            }
            else
            {
                Must("actionlint.log", "docker", ["run", "--rm", "-v", $"{Environment.CurrentDirectory}:/repo", "-w", "/repo", "rhysd/actionlint:1.7.12"], All);
            }

            Console.WriteLine("--- actionlint clean");
        }
    }
}
