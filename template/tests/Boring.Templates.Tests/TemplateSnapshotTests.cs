using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.TemplateEngine.Authoring.TemplateVerifier;

namespace Boring.Templates.Tests;

/// <summary>
/// The <c>boring</c> template's output per switch combination, compared with committed snapshots (design-template.md,
/// "Testing the template"; S17). Each snapshot holds the generated file tree, the contents of the files the switches
/// shape (hosts, solution, the module template's configuration), and what <c>dotnet new</c> printed.
/// </summary>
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

    private static string FindTestsRoot()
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

/// <summary>
/// The snapshot comparison TemplateVerifier leaves to its caller (<c>WithCustomDirectoryVerifier</c>), with MSTest's
/// <c>Assert</c> only, so Verify itself stays at its last MIT version (S17). Gap filled: writing and comparing
/// snapshot files. <c>UPDATE_SNAPSHOTS=1</c> rewrites them.
/// </summary>
internal static partial class SnapshotDirectory
{
    private const string TreeFile = "tree.txt";
    private const string FilesFolder = "files";
    private const string OutputFolder = "boring/";

    /// <summary>Files whose contents the snapshot keeps: the ones the switches change and the module template's config.</summary>
    [GeneratedRegex(@"^(std-streams/stdout\.txt|[^/]+\.slnx|src/Hosts/[^/]+/Program\.cs|src/Modules/[^/]+\.Modules/(ModuleCatalog\.cs|[^/]+\.csproj)|src/Hosts/[^/]+/[^/]+\.csproj|src/Hosts/[^/]+\.Worker/Jobs/WorkerJobs\.cs|templates/module/\.template\.config/[^/]+\.json|\.template\.config/[^/]+\.json)$")]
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
            // TemplateVerifier writes the output into a folder named after the template.
            actual[relative.StartsWith(OutputFolder, StringComparison.Ordinal) ? relative[OutputFolder.Length..] : relative] = scrubbedContent.ReplaceLineEndings("\n");
        }

        Assert.IsNotEmpty(actual, $"No generated content under {contentDirectory}.");
        var snapshot = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            [TreeFile] = string.Join('\n', actual.Keys.Where(path => !path.StartsWith("std-streams/", StringComparison.Ordinal))) + "\n",
        };
        foreach (var (relative, content) in actual.Where(file => KeptContent().IsMatch(file.Key)))
        {
            snapshot[$"{FilesFolder}/{relative}"] = Guid().Replace(content, "<guid>");   // generated per run (UserSecretsId)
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
