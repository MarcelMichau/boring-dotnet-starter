import argparse
from bisect import bisect_right
from collections import Counter
from hashlib import sha256
import json
from pathlib import Path
import re
import subprocess
import sys

from pygments.lexers import get_lexer_by_name
from pygments.lexer import RegexLexer, include
from pygments.token import Comment, String, Text
import yaml
from yaml.nodes import MappingNode, ScalarNode, SequenceNode


ROOT = Path(__file__).resolve().parents[2]
TOOL = Path(__file__).resolve().parent
BASELINE = TOOL / "baseline.json"
LEXERS = {
    ".config": "xml", ".csproj": "xml", ".props": "xml", ".slnx": "xml",
    ".targets": "xml", ".xml": "xml",
    ".json": "json", ".jsonc": "json", ".json.in": "json",
    ".sh": "bash", ".ps1": "powershell", ".py": "python",
}
YAML = {".yaml", ".yml"}
HASH_FILES = {".gitignore", ".gitattributes", ".editorconfig"}
TEMPLATE_DIRECTIVE = re.compile(
    r"//[+-]:cnd:noEmit|(?://#|<!--#|#)(?:(?:if|elseif)[ \t]+\([^\r\n]+\)|else|endif)(?:[ \t]+-->)?"
)


class BicepLexer(RegexLexer):
    tokens = {
        "code": [
            (r"//[^\r\n]*|/\*[\s\S]*?(?:\*/|\Z)", Comment),
            (r"'''[\s\S]*?(?:'''|\Z)", String),
            (r"'", String, "string"),
        ],
        "root": [include("code"), (r"[\s\S]", Text)],
        "string": [
            (r"\\[\s\S]", String),
            (r"\$\{", String.Interpol, "interpolation"),
            (r"'", String, "#pop"),
            (r"[\s\S]", String),
        ],
        "interpolation": [
            (r"\{", Text, "#push"),
            (r"\}", String.Interpol, "#pop"),
            include("code"),
            (r"[\s\S]", Text),
        ],
    }


def run(*command, **options):
    return subprocess.run(
        command, cwd=ROOT, check=True, stdout=subprocess.PIPE, **options
    ).stdout


def lexer_spans(language, source):
    for offset, token, value in get_lexer_by_name(language).get_tokens_unprocessed(source):
        if token in Comment and (language != "xml" or value.startswith("<!--")):
            yield offset, offset + len(value)


def workflow_spans(source, line_offsets):
    lines = source.splitlines(keepends=True)

    def visit(node):
        if isinstance(node, MappingNode):
            entries = {key.value: value for key, value in node.value if isinstance(key, ScalarNode)}
            script = entries.get("run")
            if isinstance(script, ScalarNode) and script.style in ("|", ">"):
                shell = entries.get("shell")
                language = {
                    "pwsh": "powershell", "powershell": "powershell", "python": "python",
                }.get(shell.value.split()[0] if isinstance(shell, ScalarNode) else "", "bash")
                first = script.start_mark.line + 1
                last = script.end_mark.line
                body = "".join(lines[first:last])
                if body.strip():
                    start = line_offsets[first]
                    for left, right in lexer_spans(language, body):
                        yield start + left, start + right
            for _, child in node.value:
                yield from visit(child)
        elif isinstance(node, SequenceNode):
            for child in node.value:
                yield from visit(child)

    yield from visit(yaml.compose(source))


def find_spans(path, source, csharp, line_offsets):
    if path.suffix == ".cs":
        encoded = source.encode()
        for left, right in csharp:
            start = len(encoded[:left].decode())
            yield start, start + len(encoded[left:right].decode())
    elif path.suffix == ".bicep":
        for offset, token, value in BicepLexer().get_tokens_unprocessed(source):
            if token in Comment:
                yield offset, offset + len(value)
    elif path.name in HASH_FILES:
        prefix = "[#;]" if path.name == ".editorconfig" else "#"
        for match in re.finditer(rf"(?m)^[ \t]*({prefix}[^\r\n]*)", source):
            yield match.span(1)
    elif path.suffix in YAML:
        previous_end = 0
        for token in yaml.scan(source):
            start = token.start_mark.index
            for match in re.finditer(r"#[^\r\n]*", source[previous_end:start]):
                yield previous_end + match.start(), previous_end + match.end()
            previous_end = max(previous_end, token.end_mark.index)
        if ".github/workflows/" in path.as_posix():
            yield from workflow_spans(source, line_offsets)
    else:
        language = LEXERS[".json.in" if path.name.endswith(".json.in") else path.suffix]
        yield from lexer_spans(language, source)


def is_directive(path, source, start, comment):
    if start == 0 and comment.startswith("#!") and path.suffix in (".sh", ".py", ".ps1", ".cs"):
        return True
    if path.parts[:3] == ("template", "content", "boring") or path.parts[:2] == (
        "spikes", "S17-post-actions"
    ):
        if TEMPLATE_DIRECTIVE.fullmatch(comment) and not source[source.rfind("\n", 0, start) + 1:start].strip():
            return True
    if path.name.endswith(".Rule.yaml") and ".ps-rule" in path.parts:
        if comment.startswith("# Synopsis:"):
            return True
    if path.suffix == ".cs" and start == 0 and comment == "// <auto-generated />":
        return True
    return False


def scan():
    paths = sorted(
        Path(name) for name in set(run(
            "git", "ls-files", "--cached", "--others", "--exclude-standard", "-z"
        ).decode().split("\0"))
        if name and (ROOT / name).is_file()
    )
    paths = [path for path in paths if (
        path.suffix in LEXERS or path.suffix in YAML or path.suffix in (".cs", ".bicep")
        or path.name in HASH_FILES or path.name.endswith(".json.in")
    )]
    csharp_paths = [path.as_posix() for path in paths if path.suffix == ".cs"]
    run("dotnet", "build", str(TOOL / "CSharpComments.csproj"), "--nologo", "-v:q")
    spans = run(
        "dotnet", str(TOOL / "bin/Debug/net11.0/CSharpComments.dll"),
        input=json.dumps(csharp_paths).encode(),
    )
    csharp = dict(zip(csharp_paths, map(json.loads, spans.splitlines()), strict=True))
    for path in paths:
        source = (ROOT / path).read_bytes().decode("utf-8-sig")
        lines = [0, *(match.end() for match in re.finditer("\n", source))]
        seen = set()
        for start, end in sorted(find_spans(path, source, csharp.get(path.as_posix()), lines)):
            comment = source[start:end].rstrip("\r\n")
            end = start + len(comment)
            if (start, end) in seen or is_directive(path, source, start, comment):
                continue
            seen.add((start, end))
            line = bisect_right(lines, start)
            yield path.as_posix(), line, start, end, comment.replace("\r\n", "\n")


def counts(comments):
    result = Counter()
    for path, _, _, _, comment in comments:
        result[path, sha256(comment.encode()).hexdigest()] += 1
    return result


def read_baseline(raw):
    return Counter({(path, digest): count for path, entries in json.loads(raw).items()
                    for digest, count in entries.items()})


def main():
    parser = argparse.ArgumentParser()
    modes = parser.add_mutually_exclusive_group()
    modes.add_argument("--inventory", action="store_true")
    modes.add_argument("--prune", action="store_true")
    parser.add_argument("--base", help="Git revision whose baseline places an upper bound on this one")
    options = parser.parse_args()
    comments = list(scan())
    if options.inventory:
        print(json.dumps(comments))
        return 0

    baseline = read_baseline(BASELINE.read_text(encoding="utf-8"))
    current = counts(comments)
    added = current - baseline
    if added:
        for path, line, _, _, comment in comments:
            key = path, sha256(comment.encode()).hexdigest()
            if added[key]:
                print(f"{path}:{line}: new comment. Put lasting rationale in an ADR.")
                added[key] -= 1
        return 1
    if options.prune:
        entries = {}
        for (path, digest), count in sorted(current.items()):
            entries.setdefault(path, {})[digest] = count
        BASELINE.write_text(json.dumps(entries, indent=2) + "\n", encoding="utf-8", newline="\n")
    elif baseline - current:
        print("Comments were removed. Run python eng/comment-lint/check.py --prune and commit the baseline.")
        return 1

    if options.base:
        path = BASELINE.relative_to(ROOT).as_posix()
        previous = subprocess.run(
            ["git", "show", f"{options.base}:{path}"], cwd=ROOT, capture_output=True,
        )
        if previous.returncode == 0 and current - read_baseline(previous.stdout):
            print("The comment baseline grew relative to the base revision.")
            return 1
        if previous.returncode:
            run("git", "cat-file", "-e", f"{options.base}^{{commit}}")
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except subprocess.CalledProcessError as error:
        if error.stdout:
            print(error.stdout.decode(errors="replace"), file=sys.stderr, end="")
        sys.exit(error.returncode)
