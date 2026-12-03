#!/usr/bin/env python3
"""Applies the registration lines `dotnet new boring-module` prints, the way a person would, so template verification
can build and test a repository with added modules.

Usage: eng/register-module.py <repo dir> <root namespace> <module> [--skip <line id>]

--skip leaves one line out (api-add, api-map, worker-add, worker-workflows, worker-jobs, migrations, apphost), to prove
the architecture tests catch it. Exits non-zero when an anchor is missing, so a changed host file fails verification.
"""
import argparse
import pathlib
import re
import sys

parser = argparse.ArgumentParser()
parser.add_argument("repo")
parser.add_argument("root")
parser.add_argument("module")
parser.add_argument("--skip", default="")
args = parser.parse_args()

repo, root, module = pathlib.Path(args.repo), args.root, args.module
hosts = repo / "src" / "Hosts"


def edit(path, changes):
    text = path.read_text(encoding="utf-8")
    for line_id, anchor, insert in changes:
        if line_id == args.skip:
            continue
        match = re.search(anchor, text, re.MULTILINE)
        if not match:
            sys.exit(f"{path}: anchor for {line_id} not found: {anchor}")
        text = text[: match.end()] + insert + text[match.end():]
    path.write_text(text, encoding="utf-8")


def using(namespace):
    # After the last top-level using directive.
    return ("using", r"(?:^using [^\n]+\n)+", f"using {namespace};\n")


edit(hosts / f"{root}.Api" / "Program.cs", [
    using(f"{root}.{module}"),
    ("api-add", r"^// Modules: one explicit line per module \(`dotnet new boring-module` prints it\)\.\n", f"builder.Add{module}();\n"),
    ("api-map", r"^// Modules: one explicit line per module\.\n", f"api.Map{module}();\n"),
])

worker = hosts / f"{root}.Worker" / "Program.cs"
worker_changes = [
    using(f"{root}.{module}"),
    ("worker-add", r"^// Modules: one explicit line per module \(`dotnet new boring-module` prints it\)\.\n", f"builder.Add{module}Worker();\n"),
]
if "builder.AddWorkflows(" in worker.read_text(encoding="utf-8"):
    worker_changes.append(("worker-workflows", r"^builder\.AddWorkflows\(workflows =>\n\{\n", f"    workflows.Add{module}Workflows();\n"))
edit(worker, worker_changes)

edit(hosts / f"{root}.Worker" / "Jobs" / "WorkerJobs.cs", [
    using(f"{root}.{module}"),
    ("worker-jobs", r"\n(?=        return jobs;\n)",
     f"        foreach (var job in {module}Module.Jobs)\n        {{\n            jobs[job.Name] = builder => builder.Add{module}Job(job.Name);\n        }}\n\n"),
])

edit(hosts / f"{root}.MigrationService" / "Program.cs", [
    using(f"{root}.{module}"),
    ("migrations", r"^// Modules: one explicit line per module \(`dotnet new boring-module` prints it\)\.\n", f"builder.Add{module}Migrations();\n"),
])

edit(hosts / f"{root}.AppHost" / "Modules.cs", [
    using(f"{root}.{module}"),
    using(f"{root}.{module}.Contracts"),
    ("apphost", r"Messaging \{ get; \} =\n    \[\n", f"        {module}Module.Messaging,\n"),
    ("apphost", r"Jobs \{ get; \} =\n    \[\n", f"        .. {module}Module.Jobs,\n"),
    ("apphost", r"Permissions \{ get; \} =\n    \[\n", f"        .. {module}Permissions.All,\n"),
])
print(f"Registered {module} in every host" + (f" except {args.skip}" if args.skip else ""))
