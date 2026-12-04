#!/usr/bin/env python3
"""Applies the catalog line `dotnet new boring-module` prints, the way a person would, so template verification can
build and test a repository with added modules.

Usage: eng/register-module.py <repo dir> <root namespace> <module>

Exits non-zero when the anchor is missing, so a changed ModuleCatalog.cs fails verification.
"""
import argparse
import pathlib
import re
import sys

parser = argparse.ArgumentParser()
parser.add_argument("repo")
parser.add_argument("root")
parser.add_argument("module")
args = parser.parse_args()

repo, root, module = pathlib.Path(args.repo), args.root, args.module
catalog = repo / "src" / "Modules" / f"{root}.Modules" / "ModuleCatalog.cs"
text = catalog.read_text(encoding="utf-8")

# The end of ModuleCatalog.All's collection expression: the new module goes last, like a person adding a line.
anchor = r"IReadOnlyList<IModule> All \{ get; \} =\n    \[\n(?:.*\n)*?(?=    \];\n)"
match = re.search(anchor, text, re.MULTILINE)
if not match:
    sys.exit(f"{catalog}: ModuleCatalog.All not found")

line = f"        new {root}.{module}.{module}Module(),\n"
catalog.write_text(text[: match.end()] + line + text[match.end():], encoding="utf-8")
print(f"Listed {module} in ModuleCatalog.All")
