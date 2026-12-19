using System.Text.Json;
using System.Text.Json.Nodes;

enum CiWorkflow { Template, Documentation }
enum Setup { None, CheckRevisions, SkipRestore, ReplaceExample, BillingConsumer, InventoryTutorial }

sealed record Module(string Name, bool WithExample = false)
{
    public static readonly Module BillingWithExample = new("Billing", WithExample: true);
    public static readonly Module Inventory = new("Inventory");
}

sealed record Switches(bool SampleModule = true, bool Workflows = true, bool GitHubCi = true)
{
    public JsonObject Provenance() => new()
    {
        ["sampleModule"] = SampleModule,
        ["workflows"] = Workflows,
        ["ci"] = GitHubCi ? "github" : "none",
    };

    public string[] Arguments() =>
    [
        .. SampleModule ? Array.Empty<string>() : ["--sample-module", "false"],
        .. Workflows ? Array.Empty<string>() : ["--workflows", "false"],
        .. GitHubCi ? Array.Empty<string>() : ["--ci", "none"],
    ];
}

sealed record VerificationCase(string Name, Switches Switches, Setup Setup = Setup.None, CiWorkflow CiWorkflow = CiWorkflow.Template)
{
    public Module[] Modules { get; init; } = [];
    public bool IsSwitchCombination => Setup is Setup.None or Setup.CheckRevisions;
    public bool HasCompatibleSetup => Setup switch
    {
        Setup.None => Modules.Length == 0,
        Setup.CheckRevisions or Setup.SkipRestore => Modules.Length == 0 && Switches == new Switches(),
        Setup.ReplaceExample => !Switches.SampleModule && Modules.Contains(Module.BillingWithExample),
        Setup.BillingConsumer => Switches.SampleModule && Modules.Contains(Module.BillingWithExample),
        Setup.InventoryTutorial => Switches.SampleModule && Modules.Contains(Module.Inventory),
        _ => false,
    };
    public string[] Arguments() => Setup == Setup.SkipRestore ? ["--skip-restore"] : Switches.Arguments();
}

static class VerificationCases
{
    public static IReadOnlyList<VerificationCase> All { get; } =
    [
        new("default", new(), Setup.CheckRevisions),
        new("no-sample", new(SampleModule: false)),
        new("no-workflows", new(Workflows: false)),
        new("no-ci", new(GitHubCi: false)),
        new("no-sample-no-workflows", new(SampleModule: false, Workflows: false)),
        new("no-sample-no-ci", new(SampleModule: false, GitHubCi: false)),
        new("no-workflows-no-ci", new(Workflows: false, GitHubCi: false)),
        new("minimal", new(SampleModule: false, Workflows: false, GitHubCi: false)),
        new("skip-restore", new(), Setup.SkipRestore),
        new("modules", new(SampleModule: false), Setup.ReplaceExample)
        {
            Modules = [Module.BillingWithExample, Module.Inventory],
        },
        new("orders-modules", new(Workflows: false), Setup.BillingConsumer)
        {
            Modules = [Module.BillingWithExample],
        },
        new("inventory", new(), Setup.InventoryTutorial, CiWorkflow.Documentation)
        {
            Modules = [Module.Inventory],
        },
    ];

    public static string Matrix() =>
        JsonSerializer.Serialize(new { @case = All.Where(c => c.CiWorkflow == CiWorkflow.Template).Select(c => c.Name) });

    public static void Validate(IReadOnlyList<VerificationCase> cases, string snapshots)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var combinations = new HashSet<Switches>();
        foreach (var item in cases)
        {
            if (!names.Add(item.Name))
            {
                throw new InvalidDataException($"Duplicate verification case '{item.Name}'.");
            }

            if (item.IsSwitchCombination && !combinations.Add(item.Switches))
            {
                throw new InvalidDataException($"Duplicate switch combination for '{item.Name}'.");
            }

            if (!item.HasCompatibleSetup)
            {
                throw new InvalidDataException($"Incompatible setup, switches or modules for '{item.Name}' ({item.Setup}).");
            }
        }

        if (combinations.Count != 8)
        {
            throw new InvalidDataException($"Expected all 8 switch combinations, found {combinations.Count}.");
        }

        var documentation = cases.Where(c => c.CiWorkflow == CiWorkflow.Documentation).ToArray();
        if (documentation is not [{ Name: "inventory", Setup: Setup.InventoryTutorial }])
        {
            throw new InvalidDataException("Documentation CI must run only the inventory tutorial.");
        }

        var remaining = Directory.EnumerateDirectories(snapshots).Select(Path.GetFileName).ToHashSet(StringComparer.Ordinal);
        foreach (var item in cases.Where(c => c.IsSwitchCombination))
        {
            var path = Path.Combine(snapshots, item.Name, "files", ".boring.json");
            if (!remaining.Remove(item.Name) || !File.Exists(path))
            {
                throw new InvalidDataException($"Missing snapshot provenance for '{item.Name}': {path}");
            }

            var actual = JsonNode.Parse(File.ReadAllText(path))?["switches"];
            var expected = item.Switches.Provenance();
            if (!JsonNode.DeepEquals(expected, actual))
            {
                throw new InvalidDataException($"Snapshot switches for '{item.Name}' differ: expected {expected.ToJsonString()}, found {actual?.ToJsonString()}.");
            }
        }

        if (remaining.Count > 0)
        {
            throw new InvalidDataException($"Unexpected snapshots: {string.Join(", ", remaining)}.");
        }
    }
}
