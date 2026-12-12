#!/usr/bin/env -S dotnet --
#:package System.CommandLine@3.0.1
#:package YamlDotNet@18.1.1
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
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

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
    static readonly Dictionary<string, string> Languages = new()
    {
        [".config"] = "xml", [".csproj"] = "xml", [".props"] = "xml", [".slnx"] = "xml", [".targets"] = "xml", [".xml"] = "xml",
        [".json"] = "json", [".jsonc"] = "json", [".json.in"] = "json",
        [".sh"] = "bash", [".ps1"] = "powershell",
    };

    static readonly HashSet<string> Yaml = [".yaml", ".yml"];
    static readonly HashSet<string> HashFiles = [".gitignore", ".gitattributes", ".editorconfig"];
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
            .Where(path => path.Length > 0 && !path.StartsWith("spikes/", StringComparison.Ordinal)
                && !path.StartsWith(".codegraph/", StringComparison.Ordinal) && File.Exists(path))
            .Distinct()
            .Where(path => Kind(path) is not null)
            .Order(StringComparer.Ordinal);
        foreach (var path in paths)
        {
            var source = File.ReadAllText(path, Encoding.UTF8);
            var lines = new List<int> { 0 };
            lines.AddRange(Regex.Matches(source, "\n").Select(match => match.Index + 1));
            var seen = new HashSet<(int, int)>();
            foreach (var (spanStart, spanEnd) in Spans(path, source, lines).Order())
            {
                var comment = source[spanStart..spanEnd].TrimEnd('\r', '\n');
                var end = spanStart + comment.Length;
                if (seen.Contains((spanStart, end)) || IsDirective(path, source, spanStart, comment))
                {
                    continue;
                }

                seen.Add((spanStart, end));
                var index = lines.BinarySearch(spanStart);
                var line = index >= 0 ? index + 1 : ~index;
                yield return new Comment(path, line, spanStart, end, comment.Replace("\r\n", "\n"));
            }
        }
    }

    static string Suffix(string path)
    {
        var name = Path.GetFileName(path);
        var dot = name.LastIndexOf('.');
        return dot > 0 && dot < name.Length - 1 ? name[dot..] : "";
    }

    static string? Kind(string path)
    {
        var name = Path.GetFileName(path);
        var suffix = Suffix(path);
        return name.EndsWith(".json.in", StringComparison.Ordinal) ? "json"
            : Languages.TryGetValue(suffix, out var language) ? language
            : Yaml.Contains(suffix) ? "yaml"
            : suffix == ".cs" ? "csharp"
            : suffix == ".bicep" ? "bicep"
            : HashFiles.Contains(name) ? "hash"
            : null;
    }

    static IEnumerable<(int Start, int End)> Spans(string path, string source, List<int> lines) => Kind(path) switch
    {
        "csharp" => CSharpSpans(source, 0),
        "bicep" => Lexers.Bicep.Comments(source).Select(token => (token.Start, token.End)),
        "hash" => Regex.Matches(source, $@"(?m)^[ \t]*({(Path.GetFileName(path) == ".editorconfig" ? "[#;]" : "#")}[^\r\n]*)")
            .Select(match => (match.Groups[1].Index, match.Groups[1].Index + match.Groups[1].Length)),
        "yaml" => YamlSpans(source).Concat(path.Contains(".github/workflows/", StringComparison.Ordinal) ? WorkflowSpans(source, lines) : []),
        var language => LexerSpans(language!, source),
    };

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

    static IEnumerable<(int Start, int End)> LexerSpans(string language, string source) => language switch
    {
        "json" => Lexers.Json(source),
        "xml" => Lexers.Xml.Comments(source).Where(token => token.Value.StartsWith("<!--", StringComparison.Ordinal)).Select(token => (token.Start, token.End)),
        "bash" => Lexers.Bash.Comments(source).Select(token => (token.Start, token.End)),
        "powershell" => Lexers.PowerShell.Comments(source).Select(token => (token.Start, token.End)),
        _ => throw new InvalidOperationException($"No lexer for {language}."),
    };

    static IEnumerable<(int Start, int End)> YamlSpans(string source)
    {
        var scanner = new YamlDotNet.Core.Scanner(new StringReader(source), skipComments: true);
        var previousEnd = 0;
        while (scanner.MoveNext())
        {
            var start = (int)scanner.Current!.Start.Index;
            if (start > previousEnd)
            {
                foreach (Match match in Regex.Matches(source[previousEnd..start], "#[^\r\n]*"))
                {
                    yield return (previousEnd + match.Index, previousEnd + match.Index + match.Length);
                }
            }

            previousEnd = Math.Max(previousEnd, (int)scanner.Current.End.Index);
        }
    }

    static IEnumerable<(int Start, int End)> WorkflowSpans(string source, List<int> lines)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(source));
        return stream.Documents.Count == 0 ? [] : Visit(stream.Documents[0].RootNode);

        IEnumerable<(int Start, int End)> Visit(YamlNode node)
        {
            if (node is YamlMappingNode mapping)
            {
                var entries = mapping.Children
                    .Where(entry => entry.Key is YamlScalarNode)
                    .ToDictionary(entry => ((YamlScalarNode)entry.Key).Value ?? "", entry => entry.Value);
                if (entries.GetValueOrDefault("run") is YamlScalarNode { Style: ScalarStyle.Literal or ScalarStyle.Folded } script)
                {
                    var shell = entries.GetValueOrDefault("shell") is YamlScalarNode { Value: { } value }
                        ? value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? ""
                        : "";
                    var language = shell is "pwsh" or "powershell" ? "powershell" : "bash";
                    var first = (int)script.Start.Line;
                    var last = (int)script.End.Line - 1;
                    if (first < lines.Count)
                    {
                        var bodyStart = lines[first];
                        var bodyEnd = last < lines.Count ? Math.Max(bodyStart, lines[last]) : source.Length;
                        var body = source[bodyStart..bodyEnd];
                        if (!string.IsNullOrWhiteSpace(body))
                        {
                            foreach (var (left, right) in LexerSpans(language, body))
                            {
                                yield return (bodyStart + left, bodyStart + right);
                            }
                        }
                    }
                }

                foreach (var span in mapping.Children.SelectMany(entry => Visit(entry.Value)))
                {
                    yield return span;
                }
            }
            else if (node is YamlSequenceNode sequence)
            {
                foreach (var span in sequence.Children.SelectMany(Visit))
                {
                    yield return span;
                }
            }
        }
    }

    static bool IsDirective(string path, string source, int start, string comment)
    {
        var parts = path.Split('/');
        var lineStart = source.LastIndexOf('\n', Math.Max(0, start - 1)) + 1;
        return (start == 0 && comment.StartsWith("#!", StringComparison.Ordinal) && Suffix(path) is ".sh" or ".ps1" or ".cs")
            || (parts is ["template", "content", "boring", ..] && TemplateDirective.IsMatch(comment)
                && string.IsNullOrWhiteSpace(source[Math.Min(lineStart, start)..start]))
            || (parts[^1].EndsWith(".Rule.yaml", StringComparison.Ordinal) && parts.Contains(".ps-rule")
                && comment.StartsWith("# Synopsis:", StringComparison.Ordinal))
            || (Suffix(path) == ".cs" && start == 0 && comment == "// <auto-generated />");
    }
}

enum Token { Other, Comment }

sealed record Rule(string Pattern, Token Token = Token.Other, params string[] Next)
{
    public Token[]? Groups { get; init; }
}

sealed record Include(string State);

sealed class RegexLexer(RegexOptions options, Dictionary<string, object[]> tokens)
{
    readonly Dictionary<string, (Regex Pattern, Rule Rule)[]> states = tokens.Keys.ToDictionary(
        name => name,
        name => Flatten(tokens, name)
            .Select(rule => (new Regex($@"\G(?:{rule.Pattern})", options | RegexOptions.CultureInvariant), rule))
            .ToArray());

    static IEnumerable<Rule> Flatten(Dictionary<string, object[]> tokens, string state) =>
        tokens[state].SelectMany(entry => entry is Include include ? Flatten(tokens, include.State) : [(Rule)entry]);

    public IEnumerable<(int Start, int End, string Value)> Comments(string text)
    {
        var stack = new List<string> { "root" };
        var position = 0;
        while (true)
        {
            var (match, rule) = states[stack[^1]]
                .Select(state => (Match: state.Pattern.Match(text, position), state.Rule))
                .FirstOrDefault(candidate => candidate.Match.Success);
            if (match is null)
            {
                if (position >= text.Length)
                {
                    yield break;
                }

                if (text[position] == '\n')
                {
                    stack = ["root"];
                }

                position++;
                continue;
            }

            if (rule.Groups is { } groups)
            {
                for (var index = 0; index < groups.Length; index++)
                {
                    var group = match.Groups[index + 1];
                    if (group.Length > 0 && groups[index] == Token.Comment)
                    {
                        yield return (group.Index, group.Index + group.Length, group.Value);
                    }
                }
            }
            else if (rule.Token == Token.Comment)
            {
                yield return (match.Index, match.Index + match.Length, match.Value);
            }

            position = match.Index + match.Length;
            foreach (var next in rule.Next)
            {
                if (next == "#pop")
                {
                    if (stack.Count > 1)
                    {
                        stack.RemoveAt(stack.Count - 1);
                    }
                }
                else
                {
                    stack.Add(next == "#push" ? stack[^1] : next);
                }
            }
        }
    }
}

static class Lexers
{
    const Token C = Token.Comment;
    const Token O = Token.Other;

    public static readonly RegexLexer Bicep = new(RegexOptions.Multiline, new()
    {
        ["code"] =
        [
            new Rule(@"//[^\r\n]*|/\*[\s\S]*?(?:\*/|\z)", C),
            new Rule(@"'''[\s\S]*?(?:'''|\z)"),
            new Rule("'", O, "string"),
        ],
        ["root"] = [new Include("code"), new Rule(@"[\s\S]")],
        ["string"] =
        [
            new Rule(@"\\[\s\S]"),
            new Rule(@"\$\{", O, "interpolation"),
            new Rule("'", O, "#pop"),
            new Rule(@"[\s\S]"),
        ],
        ["interpolation"] =
        [
            new Rule(@"\{", O, "#push"),
            new Rule(@"\}", O, "#pop"),
            new Include("code"),
            new Rule(@"[\s\S]"),
        ],
    });

    public static readonly RegexLexer Xml = new(RegexOptions.Multiline | RegexOptions.Singleline, new()
    {
        ["root"] =
        [
            new Rule(@"[^<&\s]+"),
            new Rule(@"[^<&\S]+"),
            new Rule(@"&\S*?;"),
            new Rule(@"\<\!\[CDATA\[.*?\]\]\>", C),
            new Rule("<!--.*?-->", C),
            new Rule(@"<\?.*?\?>", C),
            new Rule("<![^>]*>", C),
            new Rule(@"<\s*[\w:.-]+", O, "tag"),
            new Rule(@"<\s*/\s*[\w:.-]+\s*>"),
        ],
        ["tag"] =
        [
            new Rule(@"\s+"),
            new Rule(@"[\w.:-]+\s*=", O, "attr"),
            new Rule(@"/?\s*>", O, "#pop"),
        ],
        ["attr"] =
        [
            new Rule(@"\s+"),
            new Rule("\".*?\"", O, "#pop"),
            new Rule("'.*?'", O, "#pop"),
            new Rule(@"[^\s>]+", O, "#pop"),
        ],
    });

    public static readonly RegexLexer Bash = new(RegexOptions.Multiline, new()
    {
        ["root"] = [new Include("basic"), new Rule("`", O, "backticks"), new Include("data"), new Include("interp")],
        ["interp"] =
        [
            new Rule(@"\$\(\(", O, "math"),
            new Rule(@"\$\(", O, "paren"),
            new Rule(@"\$\{#?", O, "curly"),
            new Rule(@"\$[a-zA-Z_]\w*"),
            new Rule(@"\$(?:\d+|[#$?!_*@-])"),
            new Rule(@"\$"),
        ],
        ["basic"] =
        [
            new Rule(@"\b(if|fi|else|while|in|do|done|for|then|return|function|case|select|break|continue|until|esac|elif)(?![\w#$?!*@-])(\s*)"),
            new Rule(@"\b(alias|bg|bind|builtin|caller|cd|command|compgen|complete|declare|dirs|disown|echo|enable|eval|exec|exit|export|false|fc|fg|getopts|hash|help|history|jobs|kill|let|local|logout|popd|printf|pushd|pwd|read|readonly|set|shift|shopt|source|suspend|test|time|times|trap|true|type|typeset|ulimit|umask|unalias|unset|wait)(?=[\s)`])"),
            new Rule(@"\A#!.+\n", C),
            new Rule(@"#.*\n", C),
            new Rule(@"\\[\w\W]"),
            new Rule(@"(\b\w+)(\s*)(\+?=)"),
            new Rule(@"[\[\]{}()=]"),
            new Rule("<<<"),
            new Rule(@"<<-?\s*('?)\\?(\w+)[\w\W]+?\2"),
            new Rule(@"&&|\|\|"),
        ],
        ["data"] =
        [
            new Rule(@"(?s)\$?""(\\.|[^""\\$])*"""),
            new Rule("\"", O, "string"),
            new Rule("""(?s)\$'(\\\\|\\[0-7]+|\\.|[^'\\])*'"""),
            new Rule("(?s)'.*?'"),
            new Rule(";"),
            new Rule("&"),
            new Rule(@"\|"),
            new Rule(@"\s+"),
            new Rule(@"\d+\b"),
            new Rule("""[^=\s\[\]{}()$"'`\\<&|;]+"""),
            new Rule("<"),
        ],
        ["string"] =
        [
            new Rule("\"", O, "#pop"),
            new Rule("""(?s)(\\\\|\\[0-7]+|\\.|[^"\\$])+"""),
            new Include("interp"),
        ],
        ["curly"] =
        [
            new Rule(@"\}", O, "#pop"),
            new Rule(":-"),
            new Rule(@"\w+"),
            new Rule("""[^}:"'`$\\]+"""),
            new Rule(":"),
            new Include("root"),
        ],
        ["paren"] = [new Rule(@"\)", O, "#pop"), new Include("root")],
        ["math"] =
        [
            new Rule(@"\)\)", O, "#pop"),
            new Rule(@"\*\*|\|\||<<|>>|[-+*/%^|&<>]"),
            new Rule(@"\d+#[\da-zA-Z]+"),
            new Rule(@"\d+#(?! )"),
            new Rule(@"0[xX][\da-fA-F]+"),
            new Rule(@"\d+"),
            new Rule(@"[a-zA-Z_]\w*"),
            new Include("root"),
        ],
        ["backticks"] = [new Rule("`", O, "#pop"), new Include("root")],
    });

    static readonly string Keywords = string.Join('|', """
        while validateset validaterange validatepattern validatelength validatecount until trap switch return ref process
        param parameter in if global: local: function foreach for finally filter end elseif else dynamicparam do default
        continue cmdletbinding break begin alias \? % #script #private #local #global mandatory parametersetname position
        valuefrompipeline valuefrompipelinebypropertyname valuefromremainingarguments helpmessage try catch throw
        """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    static readonly string Operators = string.Join('|', """
        and as band bnot bor bxor casesensitive ccontains ceq cge cgt cle clike clt cmatch cne cnotcontains cnotlike
        cnotmatch contains creplace eq exact f file ge gt icontains ieq ige igt ile ilike ilt imatch ine inotcontains
        inotlike inotmatch ireplace is isnot le like lt match ne not notcontains notlike notmatch or regex replace wildcard
        """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    static readonly string Verbs = string.Join('|', """
        write where watch wait use update unregister unpublish unprotect unlock uninstall undo unblock trace test tee take
        sync switch suspend submit stop step start split sort skip show set send select search scroll save revoke resume
        restore restart resolve resize reset request repair rename remove register redo receive read push publish protect
        pop ping out optimize open new move mount merge measure lock limit join invoke install initialize import hide group
        grant get format foreach find export expand exit enter enable edit dismount disconnect disable deny debug cxnew copy
        convertto convertfrom convert connect confirm compress complete compare close clear checkpoint block backup assert
        approve aggregate add
        """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    static readonly string Aliases = string.Join('|', """
        ac asnp cat cd cfs chdir clc clear clhy cli clp cls clv cnsn compare copy cp cpi cpp curl cvpa dbp del diff dir
        dnsn ebp echo epal epcsv epsn erase etsn exsn fc fhx fl foreach ft fw gal gbp gc gci gcm gcs gdr ghy gi gjb gl gm
        gmo gp gps gpv group gsn gsnp gsv gu gv gwmi h history icm iex ihy ii ipal ipcsv ipmo ipsn irm ise iwmi iwr kill lp
        ls man md measure mi mount move mp mv nal ndr ni nmo npssc nsn nv ogv oh popd ps pushd pwd r rbp rcjb rcsn rd rdr
        ren ri rjb rm rmdir rmo rni rnp rp rsn rsnp rujb rv rvpa rwmi sajb sal saps sasv sbp sc select set shcm si sl sleep
        sls sort sp spjb spps spsv start sujb sv swmi tee trcm type wget where wjb write
        """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    static readonly string CommentHelp = string.Join('|', """
        component description example externalhelp forwardhelpcategory forwardhelptargetname functionality inputs link
        notes outputs parameter remotehelprunspace role synopsis
        """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    public static readonly RegexLexer PowerShell = new(RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Multiline, new()
    {
        ["root"] =
        [
            new Rule(@"\(", O, "child"),
            new Rule(@"\s+"),
            new Rule($@"^(\s*#[#\s]*)(\.(?:{CommentHelp}))([^\n]*$)") { Groups = [C, O, C] },
            new Rule(@"#[^\n]*?$", C),
            new Rule("(&lt;|<)#", C, "multline"),
            new Rule("@\"\n", O, "heredoc-double"),
            new Rule("@'\n.*?\n'@"),
            new Rule("""`['"$@-]"""),
            new Rule("\"", O, "string"),
            new Rule("'([^']|'')*'"),
            new Rule(@"(\$|@@|@)((global|script|private|env):)?\w+"),
            new Rule($@"({Keywords})\b"),
            new Rule($@"-({Operators})\b"),
            new Rule($@"({Verbs})-[a-z_]\w*\b"),
            new Rule($@"({Aliases})\s"),
            new Rule(@"\[[a-z_\[][\w. `,\[\]]*\]"),
            new Rule(@"-[a-z_]\w*"),
            new Rule(@"\w+"),
            new Rule(@"[.,;:@{}\[\]$()=+*/\\&%!~?^`|<>-]"),
        ],
        ["child"] = [new Rule(@"\)", O, "#pop"), new Include("root")],
        ["multline"] =
        [
            new Rule("[^#&.]+", C),
            new Rule("#(>|&gt;)", C, "#pop"),
            new Rule($@"\.({CommentHelp})"),
            new Rule("[#&.]", C),
        ],
        ["string"] =
        [
            new Rule("""`[0abfnrtv'"$`]"""),
            new Rule("""[^$`"]+"""),
            new Rule(@"\$\(", O, "child"),
            new Rule("\"\""),
            new Rule("[`$]"),
            new Rule("\"", O, "#pop"),
        ],
        ["heredoc-double"] =
        [
            new Rule("\n\"@", O, "#pop"),
            new Rule(@"\$\(", O, "child"),
            new Rule("[^@\n]+\"]"),
            new Rule("."),
        ],
    });

    public static IEnumerable<(int Start, int End)> Json(string text)
    {
        var index = 0;
        while (index < text.Length)
        {
            if (text[index] == '"')
            {
                index = SkipString(text, index + 1);
            }
            else if (text[index] == '/' && index + 1 < text.Length && text[index + 1] == '/')
            {
                var end = text.IndexOf('\n', index);
                end = end < 0 ? text.Length : end;
                yield return (index, end);
                index = end;
            }
            else if (text[index] == '/' && index + 1 < text.Length && text[index + 1] == '*')
            {
                var close = text.IndexOf("*/", index + 2, StringComparison.Ordinal);
                if (close < 0)
                {
                    yield break;
                }

                yield return (index, close + 2);
                index = close + 2;
            }
            else
            {
                index++;
            }
        }
    }

    static int SkipString(string text, int index)
    {
        var escape = false;
        var unicode = 0;
        for (; index < text.Length; index++)
        {
            var character = text[index];
            if (unicode > 0)
            {
                unicode = Uri.IsHexDigit(character) ? unicode - 1 : 0;
                escape = unicode > 0;
            }
            else if (escape)
            {
                unicode = character == 'u' ? 4 : 0;
                escape = unicode > 0;
            }
            else if (character == '\\')
            {
                escape = true;
            }
            else if (character == '"')
            {
                return index + 1;
            }
        }

        return text.Length;
    }
}
