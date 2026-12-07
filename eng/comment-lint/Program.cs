using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis.CSharp;

var paths = JsonSerializer.Deserialize<string[]>(Console.In.ReadToEnd())!;
var options = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

foreach (var path in paths)
{
    var source = File.ReadAllText(path);
    var spans = FindComments(source, 0).Select(span => new[]
    {
        Encoding.UTF8.GetByteCount(source.AsSpan(0, span.Start)),
        Encoding.UTF8.GetByteCount(source.AsSpan(0, span.End)),
    });
    Console.WriteLine(JsonSerializer.Serialize(spans));
}

IEnumerable<(int Start, int End)> FindComments(string source, int offset)
{
    var root = CSharpSyntaxTree.ParseText(source, options).GetRoot();
    foreach (var trivia in root.DescendantTrivia(descendIntoTrivia: true))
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
                foreach (var comment in FindComments(trivia.ToFullString(), offset + trivia.FullSpan.Start))
                    yield return comment;
                break;
        }
    }
}
