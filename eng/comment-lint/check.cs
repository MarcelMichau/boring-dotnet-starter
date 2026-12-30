#!/usr/bin/env -S dotnet --
#:package System.CommandLine@3.0.1
#:include $(RoslynTargetsPath)/bincore/Microsoft.CodeAnalysis.dll
#:include $(RoslynTargetsPath)/bincore/Microsoft.CodeAnalysis.CSharp.dll
#:include ../shared/Shell.cs

using System.CommandLine;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;

var inventory = new Option<bool>("--inventory") { Description = "Print every comment as JSON: path, line, start, end and text." };
var prune = new Option<bool>("--prune") { Description = "Rewrite the baseline to the current comments, once none were added." };
var baseRevision = new Option<string?>("--base") { Description = "Git revision whose baseline places an upper bound on this one." };
var command = new RootCommand("Fails when a source comment is added beyond eng/comment-lint/baseline.json.") { inventory, prune, baseRevision };
command.Validators.Add(result =>
{
    if (result.GetValue(inventory) && result.GetValue(prune))
    {
        result.AddError("--inventory and --prune can't be combined.");
    }
});
command.SetAction(parse => Lint.Run(parse.GetValue(inventory), parse.GetValue(prune), parse.GetValue(baseRevision)));
return command.Parse(args).Invoke();

sealed record Comment(string Path, int Line, int Start, int End, string Text)
{
    public (string Path, string Digest) Key => (Path, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Text))));
}

static class Lint
{
    const string BaselinePath = "eng/comment-lint/baseline.json";

    public static int Run(bool inventory, bool prune, string? baseRevision)
    {
        Environment.CurrentDirectory = Path.GetFullPath(Path.Combine((string)AppContext.GetData("EntryPointFileDirectoryPath")!, "..", ".."));
        var comments = Sources.Scan().ToList();
        if (inventory)
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            Console.WriteLine(JsonSerializer.Serialize(
                comments.Select(comment => new object[] { comment.Path, comment.Line, comment.Start, comment.End, comment.Text }),
                new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            return 0;
        }

        var baseline = ReadBaseline(File.ReadAllText(BaselinePath));
        var current = Count(comments);
        var added = Subtract(current, baseline);
        if (added.Count > 0)
        {
            foreach (var comment in comments)
            {
                if (added.GetValueOrDefault(comment.Key) > 0)
                {
                    Console.WriteLine($"{comment.Path}:{comment.Line}: new comment. Put lasting rationale in an ADR.");
                    added[comment.Key]--;
                }
            }

            return 1;
        }

        if (prune)
        {
            WriteBaseline(current);
        }
        else if (Subtract(baseline, current).Count > 0)
        {
            Console.WriteLine("Comments were removed. Run dotnet eng/comment-lint/check.cs -- --prune and commit the baseline.");
            return 1;
        }

        if (!string.IsNullOrEmpty(baseRevision))
        {
            var previous = Shell.Read("git", ["show", $"{baseRevision}:{BaselinePath}"]);
            var exitCode = previous.ExitStatus.ExitCode;
            if (exitCode == 0 && Subtract(current, ReadBaseline(previous.StandardOutput)).Count > 0)
            {
                Console.WriteLine("The comment baseline grew relative to the base revision.");
                return 1;
            }

            if (exitCode != 0)
            {
                var commit = Shell.Read("git", ["cat-file", "-e", $"{baseRevision}^{{commit}}"]);
                if (commit.ExitStatus.ExitCode != 0)
                {
                    Console.Error.Write(commit.StandardError);
                    return commit.ExitStatus.ExitCode;
                }
            }
        }

        return 0;
    }

    static Dictionary<(string Path, string Digest), int> Count(IEnumerable<Comment> comments) =>
        comments.GroupBy(comment => comment.Key).ToDictionary(group => group.Key, group => group.Count());

    static Dictionary<(string Path, string Digest), int> Subtract(
        Dictionary<(string Path, string Digest), int> left, Dictionary<(string Path, string Digest), int> right) =>
        left.Select(entry => (entry.Key, Count: entry.Value - right.GetValueOrDefault(entry.Key)))
            .Where(entry => entry.Count > 0)
            .ToDictionary(entry => entry.Key, entry => entry.Count);

    static Dictionary<(string Path, string Digest), int> ReadBaseline(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, int>>>(json)!
            .SelectMany(file => file.Value.Select(entry => (Key: (file.Key, entry.Key), entry.Value)))
            .ToDictionary(entry => entry.Key, entry => entry.Value);

    static void WriteBaseline(Dictionary<(string Path, string Digest), int> counts)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, NewLine = "\n" }))
        {
            writer.WriteStartObject();
            foreach (var file in counts.GroupBy(entry => entry.Key.Path).OrderBy(file => file.Key, StringComparer.Ordinal))
            {
                writer.WriteStartObject(file.Key);
                foreach (var (key, count) in file.OrderBy(entry => entry.Key.Digest, StringComparer.Ordinal))
                {
                    writer.WriteNumber(key.Digest, count);
                }

                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        }

        File.WriteAllText(BaselinePath, Encoding.UTF8.GetString(stream.ToArray()) + "\n");
    }
}

static class Sources
{
    const string DoubleQuoted = @"""(?:\\.|[^""\\\r\n])*""";
    const string SingleQuoted = @"'(?:\\.|[^'\\\r\n])*'";

    static readonly Regex Xml = Pattern("(?<comment><!--.*?-->)");
    static readonly Regex Slash = Pattern($@"{DoubleQuoted}|'''.*?'''|{SingleQuoted}|(?<comment>(?<!:)//[^\r\n]*|/\*.*?\*/)");
    static readonly Regex Hash = Pattern($@"{DoubleQuoted}|'[^'\r\n]*'|(?<comment><#.*?#>|(?<!\S)#[^\r\n]*)");
    static readonly Regex IgnoreFile = Pattern(@"^[ \t]*(?<comment>#[^\r\n]*)");
    static readonly Regex EditorConfig = Pattern(@"^[ \t]*(?<comment>[#;][^\r\n]*)");
    static readonly Regex TemplateDirective = new(
        @"^(?://[+-]:cnd:noEmit|(?://#|<!--#|#)(?:(?:if|elseif)[ \t]+\([^\r\n]+\)|else|endif)(?:[ \t]+-->)?)\z");

    public static IEnumerable<Comment> Scan()
    {
        var listed = Shell.Read("git", ["ls-files", "--cached", "--others", "--exclude-standard", "-z"]);
        if (listed.ExitStatus.ExitCode != 0)
        {
            throw new InvalidOperationException($"git ls-files failed: {listed.StandardError}");
        }

        var paths = listed.StandardOutput.Split('\0')
            .Where(path => path.Length > 0
                && !path.StartsWith(".codegraph/", StringComparison.Ordinal) && File.Exists(path))
            .Distinct()
            .Order(StringComparer.Ordinal);
        foreach (var path in paths)
        {
            var isCSharp = path.EndsWith(".cs", StringComparison.Ordinal);
            var pattern = PatternFor(path);
            if (!isCSharp && pattern is null)
            {
                continue;
            }

            var source = File.ReadAllText(path, Encoding.UTF8);
            var spans = isCSharp ? CSharpSpans(source, 0) : PatternSpans(pattern!, source);
            foreach (var (start, spanEnd) in spans.Distinct().Order())
            {
                var comment = source[start..spanEnd].TrimEnd('\r', '\n');
                if (!IsDirective(path, source, start, comment))
                {
                    var line = source.AsSpan(0, start).Count('\n') + 1;
                    yield return new Comment(path, line, start, start + comment.Length, comment.Replace("\r\n", "\n"));
                }
            }
        }
    }

    static Regex Pattern(string pattern) =>
        new(pattern, RegexOptions.Singleline | RegexOptions.Multiline | RegexOptions.CultureInvariant);

    static Regex? PatternFor(string path) => Path.GetFileName(path) switch
    {
        ".gitignore" or ".gitattributes" => IgnoreFile,
        ".editorconfig" => EditorConfig,
        var name when name.EndsWith(".json.in", StringComparison.Ordinal) => Slash,
        var name => Path.GetExtension(name) switch
        {
            ".config" or ".csproj" or ".props" or ".slnx" or ".targets" or ".xml" => Xml,
            ".json" or ".jsonc" or ".bicep" => Slash,
            ".sh" or ".ps1" or ".yaml" or ".yml" => Hash,
            _ => null,
        },
    };

    static IEnumerable<(int Start, int End)> PatternSpans(Regex pattern, string source) =>
        pattern.Matches(source).Select(match => match.Groups["comment"]).Where(comment => comment.Success)
            .Select(comment => (comment.Index, comment.Index + comment.Length));

    static IEnumerable<(int Start, int End)> CSharpSpans(string source, int offset)
    {
        var options = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        foreach (var trivia in CSharpSyntaxTree.ParseText(source, options).GetRoot().DescendantTrivia(descendIntoTrivia: true))
        {
            switch (trivia.Kind())
            {
                case SyntaxKind.SingleLineCommentTrivia:
                case SyntaxKind.MultiLineCommentTrivia:
                case SyntaxKind.SingleLineDocumentationCommentTrivia:
                case SyntaxKind.MultiLineDocumentationCommentTrivia:
                    yield return (offset + trivia.FullSpan.Start, offset + trivia.FullSpan.End);
                    break;
                case SyntaxKind.DisabledTextTrivia:
                    foreach (var span in CSharpSpans(trivia.ToFullString(), offset + trivia.FullSpan.Start))
                    {
                        yield return span;
                    }

                    break;
            }
        }
    }

    static bool IsDirective(string path, string source, int start, string comment)
    {
        var parts = path.Split('/');
        var lineStart = source.LastIndexOf('\n', Math.Max(0, start - 1)) + 1;
        return (start == 0 && comment.StartsWith("#!", StringComparison.Ordinal) && Path.GetExtension(path) is ".sh" or ".ps1" or ".cs")
            || (parts is ["template", "content", "boring", ..] && TemplateDirective.IsMatch(comment)
                && string.IsNullOrWhiteSpace(source[Math.Min(lineStart, start)..start]))
            || (parts[^1].EndsWith(".Rule.yaml", StringComparison.Ordinal) && parts.Contains(".ps-rule")
                && comment.StartsWith("# Synopsis:", StringComparison.Ordinal))
            || (Path.GetExtension(path) == ".cs" && start == 0 && comment == "// <auto-generated />");
    }
}
