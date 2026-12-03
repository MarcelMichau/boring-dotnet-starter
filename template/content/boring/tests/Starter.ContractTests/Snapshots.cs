using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Starter.ContractTests;

/// <summary>
/// Committed snapshot files at the repository root (<c>openapi/</c>, <c>contracts/</c>). A difference fails the test
/// until the snapshot is updated in the same pull request, where review sees it. <c>UPDATE_SNAPSHOTS=1</c> rewrites them.
/// </summary>
internal static class Snapshots
{
    private static readonly JsonSerializerOptions s_write = new()
    {
        WriteIndented = true,
        IndentSize = 2,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,   // readable diffs (no ' for ')
    };

    public static bool Updating { get; } = Environment.GetEnvironmentVariable("UPDATE_SNAPSHOTS") == "1";

    /// <summary>The folder holding the .slnx.</summary>
    public static DirectoryInfo RepositoryRoot { get; } = FindRepositoryRoot();

    public static string PathOf(string relativePath) => Path.Combine(RepositoryRoot.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>Stable text for a JSON document: indented, LF line endings, trailing newline.</summary>
    public static string Format(JsonNode node) => node.ToJsonString(s_write).ReplaceLineEndings("\n") + "\n";

    public static JsonNode? Read(string path) => File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) : null;

    /// <summary>Asserts the committed file matches; in update mode writes it instead.</summary>
    public static void AssertMatches(string relativePath, JsonNode actual, string what)
    {
        var path = PathOf(relativePath);
        var text = Format(actual);
        if (Updating)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
            return;
        }

        Assert.IsTrue(File.Exists(path), $"{relativePath} is missing. {UpdateHint(what)}");
        var committed = File.ReadAllText(path).ReplaceLineEndings("\n");
        if (committed != text)
        {
            Assert.Fail($"{what} differs from the committed {relativePath}{FirstDifference(committed, text)}. {UpdateHint(what)}");
        }
    }

    public static string UpdateHint(string what) =>
        $"If the change to the {what} is intended, run `UPDATE_SNAPSHOTS=1 dotnet test --project tests/{typeof(Snapshots).Assembly.GetName().Name}` and commit the result.";

    private static string FirstDifference(string expected, string actual)
    {
        var expectedLines = expected.Split('\n');
        var actualLines = actual.Split('\n');
        for (var line = 0; line < Math.Max(expectedLines.Length, actualLines.Length); line++)
        {
            var committed = line < expectedLines.Length ? expectedLines[line] : "<end of file>";
            var generated = line < actualLines.Length ? actualLines[line] : "<end of file>";
            if (committed != generated)
            {
                return $" at line {line + 1}: committed `{committed.Trim()}`, generated `{generated.Trim()}`";
            }
        }

        return string.Empty;
    }

    private static DirectoryInfo FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (directory.EnumerateFiles("*.slnx").Any())
            {
                return directory;
            }
        }

        throw new InvalidOperationException($"No .slnx found above {AppContext.BaseDirectory}.");
    }
}
