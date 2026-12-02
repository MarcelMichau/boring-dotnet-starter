using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.TemplateEngine.Authoring.TemplateVerifier;

namespace Spike.Templates.Tests;

[TestClass]
public sealed class TemplateSnapshotTests
{
    private static readonly string SpikeRoot =
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));

    private static readonly string TemplatePath = Path.Combine(SpikeRoot, "content", "boring");
    private static readonly string SnapshotsRoot = Path.Combine(SpikeRoot, "tests", "Snapshots");

    [TestMethod]
    public async Task Boring_default_matches_snapshot()
    {
        var options = new TemplateVerifierOptions("s17-boring")
        {
            TemplatePath = TemplatePath,
            TemplateSpecificArgs = ["-n", "Acme.Shop", "--skipRestore", "true"],
            VerifyCommandOutput = true,
            ScenarioName = "default",
            OutputDirectory = Path.Combine(Path.GetTempPath(), "s17-verifier", Guid.NewGuid().ToString("N")),
        }.WithCustomDirectoryVerifier(SnapshotDirectory.Verifier(Path.Combine(SnapshotsRoot, "default")));

        var engine = new VerificationEngine(NullLoggerFactory.Instance);
        await engine.Execute(Options.Create(options));
    }
}

/// <summary>
/// Minimal snapshot comparison over TemplateVerifier's scrubbed content, using MSTest's Assert only.
/// Set UPDATE_SNAPSHOTS=1 to (re)write the expected files.
/// </summary>
internal static class SnapshotDirectory
{
    public static VerifyDirectory Verifier(string expectedRoot) => async (contentDirectory, contentFetcher) =>
    {
        var update = Environment.GetEnvironmentVariable("UPDATE_SNAPSHOTS") == "1";
        var actual = new SortedDictionary<string, string>(StringComparer.Ordinal);
        // contentDirectory is the output root; file paths may come back relative to it or absolute.
        var outputRoot = Path.GetFullPath(contentDirectory);
        await foreach (var (filePath, scrubbedContent) in contentFetcher.Value)
        {
            var relative = Path.GetRelativePath(outputRoot, Path.GetFullPath(filePath, outputRoot)).Replace('\\', '/');
            Assert.IsFalse(relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative), $"Unexpected path {filePath} (content dir {contentDirectory})");
            actual[relative] = scrubbedContent.ReplaceLineEndings("\n");
        }

        Assert.IsNotEmpty(actual, $"No generated content under {contentDirectory} (update={update}).");

        if (update)
        {
            if (Directory.Exists(expectedRoot)) Directory.Delete(expectedRoot, recursive: true);
            foreach (var (relative, content) in actual)
            {
                var target = Path.Combine(expectedRoot, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                await File.WriteAllTextAsync(target, content);
            }
            Console.WriteLine($"Wrote {actual.Count} files to {expectedRoot}");
            return;
        }

        Assert.IsTrue(Directory.Exists(expectedRoot), $"No snapshot at {expectedRoot}. Run with UPDATE_SNAPSHOTS=1.");
        var expected = Directory.EnumerateFiles(expectedRoot, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(expectedRoot, f).Replace('\\', '/'), f => File.ReadAllText(f).ReplaceLineEndings("\n"), StringComparer.Ordinal);

        CollectionAssert.AreEquivalent(expected.Keys.Order().ToList(), actual.Keys.ToList(), "Generated file set differs from snapshot.");
        foreach (var (relative, content) in actual)
        {
            Assert.AreEqual(expected[relative], content, $"Content differs: {relative}");
        }
    };
}
