using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.TemplateEngine.Authoring.TemplateVerifier;

namespace Boring.Templates.Tests;

[TestClass]
public sealed class TemplateSnapshotTests
{
    private static readonly string s_testsRoot = FindTestsRoot();
    private static readonly string s_templatePath = Path.GetFullPath(Path.Combine(s_testsRoot, "..", "content", "boring"));
    private static readonly string s_snapshotsRoot = Path.Combine(s_testsRoot, "Boring.Templates.Tests", "Snapshots");

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [DataRow("default")]
    [DataRow("no-sample", "--sample-module", "false")]
    [DataRow("no-workflows", "--workflows", "false")]
    [DataRow("no-ci", "--ci", "none")]
    [DataRow("no-sample-no-workflows", "--sample-module", "false", "--workflows", "false")]
    [DataRow("no-sample-no-ci", "--sample-module", "false", "--ci", "none")]
    [DataRow("no-workflows-no-ci", "--workflows", "false", "--ci", "none")]
    [DataRow("minimal", "--sample-module", "false", "--workflows", "false", "--ci", "none")]
    public async Task Boring_SwitchCombination_MatchesItsSnapshot(string scenario, params string[] switches)
    {
        var output = Path.Combine(Path.GetTempPath(), "boring-template-tests", Guid.NewGuid().ToString("N"));
        var options = new TemplateVerifierOptions("boring")
        {
            TemplatePath = s_templatePath,
            TemplateSpecificArgs = ["-n", "Acme.Shop", "--skip-restore", .. switches],
            VerifyCommandOutput = true,
            ScenarioName = scenario,
            OutputDirectory = output,
            DisableDiffTool = true,
        }.WithCustomDirectoryVerifier(SnapshotDirectory.Verifier(Path.Combine(s_snapshotsRoot, scenario)));

        try
        {
            await new VerificationEngine(NullLoggerFactory.Instance).Execute(Options.Create(options), TestContext.CancellationToken);
        }
        finally
        {
            if (Directory.Exists(output))
            {
                Directory.Delete(output, recursive: true);
            }
        }
    }

    internal static string FindTestsRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Boring.Templates.Tests", "Boring.Templates.Tests.csproj")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException($"template/tests not found above {AppContext.BaseDirectory}.");
    }
}

internal static partial class SnapshotDirectory
{
    private const string TreeFile = "tree.txt";
    private const string FilesFolder = "files";
    private const string OutputFolder = "boring/";

    [GeneratedRegex(@"^(std-streams/stdout\.txt|[^/]+\.slnx|src/Hosts/[^/]+/Program\.cs|src/Modules/[^/]+\.Modules/(ModuleCatalog\.cs|[^/]+\.csproj)|src/Hosts/[^/]+/[^/]+\.csproj|src/Hosts/[^/]+\.Worker/Jobs/WorkerJobs\.cs|templates/module/\.template\.config/[^/]+\.json|\.template\.config/[^/]+\.json|\.boring\.json)$")]
    private static partial Regex KeptContent();

    [GeneratedRegex("[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}")]
    private static partial Regex Guid();

    public static VerifyDirectory Verifier(string expectedRoot) => async (contentDirectory, contentFetcher) =>
    {
        var outputRoot = Path.GetFullPath(contentDirectory);
        var actual = new SortedDictionary<string, string>(StringComparer.Ordinal);
        await foreach (var (filePath, scrubbedContent) in contentFetcher.Value)
        {
            var relative = Path.GetRelativePath(outputRoot, Path.GetFullPath(filePath, outputRoot)).Replace('\\', '/');
            Assert.IsFalse(relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative), $"Unexpected path {filePath} (content dir {contentDirectory})");
            actual[relative.StartsWith(OutputFolder, StringComparison.Ordinal) ? relative[OutputFolder.Length..] : relative] = scrubbedContent.ReplaceLineEndings("\n");
        }

        Assert.IsNotEmpty(actual, $"No generated content under {contentDirectory}.");
        const string postAction = "\n\nProcessing post-creation actions...";
        if (!OperatingSystem.IsWindows())
        {
            const string stdout = "std-streams/stdout.txt";
            StringAssert.EndsWith(actual[stdout], postAction);
            actual[stdout] = actual[stdout][..^postAction.Length];
        }

        var readme = actual["README.md"];
        StringAssert.Contains(actual["src/Modules/README.md"], "../../README.md#add-a-module");
        StringAssert.Contains(readme, "## Add a module");
        StringAssert.Contains(readme, "dotnet ef migrations remove --offline");
        StringAssert.Contains(readme, "ASPIRE_CONTAINER_RUNTIME");
        const string ordersContext = "src/Modules/Orders/Acme.Shop.Orders/Persistence/OrdersDbContext.cs";
        Assert.AreEqual(actual.ContainsKey(ordersContext), readme.Contains($"({ordersContext})", StringComparison.Ordinal));
        const string samples = "tests/Acme.Shop.Testing/AuthorizationRouteSamples.cs";
        Assert.IsTrue(actual.ContainsKey(samples));
        StringAssert.Contains(readme, $"({samples})");
        var scope = actual.ContainsKey(ordersContext) ? "Orders.Read" : "Example.Read";
        StringAssert.Contains(readme, $"dotnet scripts/dev-token.cs -- --scope {scope}");
        Assert.AreEqual(!actual.ContainsKey(ordersContext), readme.Contains("placeholder scope", StringComparison.Ordinal));
        Assert.DoesNotContain("--scope Billing.Read", readme);
        StringAssert.Contains(actual["docs/external-services.md"], "ConfigureStandardBudget");
        var mint = readme.IndexOf("dotnet scripts/dev-token.cs", StringComparison.Ordinal);
        Assert.IsTrue(mint >= 0 && mint < readme.IndexOf("dotnet aspire run", StringComparison.Ordinal));
        var snapshot = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            [TreeFile] = string.Join('\n', actual.Keys.Where(path => !path.StartsWith("std-streams/", StringComparison.Ordinal))) + "\n",
        };
        foreach (var (relative, content) in actual.Where(file => KeptContent().IsMatch(file.Key)))
        {
            snapshot[$"{FilesFolder}/{relative}"] = Guid().Replace(content, "<guid>");
        }

        if (Environment.GetEnvironmentVariable("UPDATE_SNAPSHOTS") == "1")
        {
            if (Directory.Exists(expectedRoot))
            {
                Directory.Delete(expectedRoot, recursive: true);
            }

            foreach (var (relative, content) in snapshot)
            {
                var target = Path.Combine(expectedRoot, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                await File.WriteAllTextAsync(target, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }

            return;
        }

        Assert.IsTrue(Directory.Exists(expectedRoot), $"No snapshot at {expectedRoot}. Run the tests with UPDATE_SNAPSHOTS=1 and review the files.");
        var expected = Directory.EnumerateFiles(expectedRoot, "*", SearchOption.AllDirectories)
            .ToDictionary(file => Path.GetRelativePath(expectedRoot, file).Replace('\\', '/'), file => File.ReadAllText(file).ReplaceLineEndings("\n"), StringComparer.Ordinal);

        var differences = new List<string>();
        differences.AddRange(expected.Keys.Except(snapshot.Keys).Select(path => $"missing: {path}"));
        differences.AddRange(snapshot.Keys.Except(expected.Keys).Select(path => $"new: {path}"));
        foreach (var (relative, content) in snapshot.Where(file => expected.TryGetValue(file.Key, out var before) && before != file.Value))
        {
            differences.Add($"changed: {relative}{Environment.NewLine}{FirstDifference(expected[relative], content)}");
        }

        Assert.IsEmpty(differences, $"The generated output differs from {expectedRoot}. If the change is intended, run with UPDATE_SNAPSHOTS=1 and commit the snapshot.{Environment.NewLine}{string.Join(Environment.NewLine, differences)}");
    };

    private static string FirstDifference(string expected, string actual)
    {
        var before = expected.Split('\n');
        var after = actual.Split('\n');
        for (var line = 0; line < Math.Max(before.Length, after.Length); line++)
        {
            var was = line < before.Length ? before[line] : "<end>";
            var now = line < after.Length ? after[line] : "<end>";
            if (was != now)
            {
                return $"  line {line + 1}:{Environment.NewLine}  - {was}{Environment.NewLine}  + {now}";
            }
        }

        return "  (line endings only)";
    }
}
