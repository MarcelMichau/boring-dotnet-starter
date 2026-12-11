#!/usr/bin/env python3
"""Import the pinned FSG domain into an already generated SurveyFit/Surveys module.

This proves domain portability only; it does not wire persistence or HTTP endpoints.
"""
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import sys

source, app = (Path(arg).resolve() for arg in sys.argv[1:])
expected = "d29f50a03cf8a9e01aab4528fb15184069ba5d77"
actual = subprocess.check_output(["git", "-C", str(source), "rev-parse", "HEAD"], text=True).strip()
if actual != expected:
    raise SystemExit(f"Expected FSG {expected}, got {actual}")
if subprocess.check_output(["git", "-C", str(source), "status", "--porcelain"], text=True).strip():
    raise SystemExit("Use a clean pinned FSG checkout so provenance is reproducible")
application = source / "src/server/FakeSurveyGenerator.Application"
module = app / "src/Modules/Surveys/SurveyFit.Surveys"
target = module / "Imported"
target.mkdir(exist_ok=False)
manifest = []
paths = list((application / "Domain").rglob("*.cs"))
paths += [application / "DomainEvents" / name for name in ["IDomainEvent.cs", "DomainEvent.cs"]]
for path in sorted(paths):
    raw = path.read_bytes()
    content = raw.decode("utf-8-sig")
    content = content.replace("using JetBrains.Annotations;\n", "").replace("    [UsedImplicitly]\n", "")
    content = content.replace("FakeSurveyGenerator.Application", "SurveyFit.Surveys.Imported")
    # This probe uses the template's explicit-time convention. The full port would
    # receive TimeProvider in the use case and pass GetUtcNow() into the aggregate.
    if path.name == "Survey.cs":
        content = content.replace("NonEmptyString respondentType) : this()", "NonEmptyString respondentType, DateTimeOffset createdAt) : this()")
        content = content.replace("new SurveyCreatedDomainEvent(this)", "new SurveyCreatedDomainEvent(this, createdAt)")
    if path.name == "SurveyCreatedDomainEvent.cs":
        content = content.replace("Survey survey)", "Survey survey, DateTimeOffset createdAt)")
        content = content.replace("DateTimeOffset.Now", "createdAt")
    # Only the module entry point is public in a boring module.
    for declaration in ["sealed class", "abstract class", "class", "interface", "abstract record"]:
        content = content.replace(f"public {declaration} ", f"internal {declaration} ")
    if path.name == "NonEmptyString.cs":
        content = content.replace("using CSharpFunctionalExtensions;\n", "")
        content = content.replace("internal sealed class NonEmptyString : ValueObject", "internal sealed record NonEmptyString")
        content = content.replace("    protected override IEnumerable<IComparable> GetEqualityComponents()\n    {\n        yield return Value;\n    }", "")
    destination = target / path.relative_to(application)
    destination.parent.mkdir(parents=True, exist_ok=True)
    destination.write_text(content)
    manifest.append({"path": str(path.relative_to(source)), "sourceSha256": hashlib.sha256(raw).hexdigest(),
                     "importedSha256": hashlib.sha256(content.encode()).hexdigest()})
shutil.copyfile(source / "LICENSE", target / "FSG-LICENSE")
(target / "manifest.json").write_text(json.dumps({"sourceCommit": actual, "files": manifest}, indent=2) + "\n")
tests = app / "tests/Modules/Surveys/SurveyFit.Surveys.Tests"
shutil.copyfile(Path(__file__).with_name("SurveyBehaviorTests.cs"), tests / "SurveyBehaviorTests.cs")
print(f"Imported {len(paths)} domain/support files; provenance in {target / 'manifest.json'}")
