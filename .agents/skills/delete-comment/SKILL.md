---
name: delete-comment
description: Review and remove source comments in Boring .NET Starter, preserve rationale in ADRs, file issues for workarounds, and reduce the comment lint baseline.
---

# Delete comments

Use the requested paths or the whole repository when no paths are supplied. Install the scanner dependencies with `python -m pip install -r eng/comment-lint/requirements.txt` and run `python eng/comment-lint/check.py --inventory`. Each entry gives the path, starting line, character offsets, and comment text. Inspect each comment alongside the code and the relevant design, build or spike record. Consecutive lines that express one idea can be reviewed together.

| Category | Action |
| --- | --- |
| Tautology | Delete prose that repeats the code or test. |
| Stale | Verify the referenced behavior changed, then delete the comment. |
| Excuse | Verify the workaround or implementation gap. File a repository issue describing the affected code, the failure mode and how to verify a fix. Delete the comment after the issue is filed. |
| Decision Record | Record the constraint, decision and rationale in the relevant ADR under `docs/adr/`, or create a numbered ADR. Delete the comment. |

Preserve functional syntax such as template directives, shebangs, generated-code markers and PSRule synopsis metadata. When a comment mixes rationale and a workaround, record the rationale in the ADR and track the workaround in its issue. Preserve the author's meaning and follow the approval rule in `AGENTS.md` for changes to settled design.

Remove comment-only lines and trim inline comments while keeping the surrounding code intact. If template output changes, regenerate and verify the affected snapshots using [the template verification commands](../../../docs/developing.md). Run the checks for the files touched.

Run `python eng/comment-lint/check.py --prune` and then `python eng/comment-lint/check.py`. The baseline may only shrink. Report the review scope, removals by category, issue and ADR links, outstanding comments and estimated additional lines removable. Count comment-only lines separately from inline comments, which shorten existing lines.
