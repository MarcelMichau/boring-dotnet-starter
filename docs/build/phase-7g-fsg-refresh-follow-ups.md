# Phase 7g — FSG refresh follow-ups

- **Date**: 2026-12-11
- **Status**: built in three pull requests: the quick fixes, delegated-only endpoints, and upgrade readiness. The
  template snapshots are updated.
- **Why**: refreshing the Fake Survey Generator (FSG) experiment onto the template after phase 7f (issue #9, comment
  "FSG refreshed to `7f2f733`") found four template issues and showed what an upgrade script would have to handle. The
  user chose the shape of delegated-only endpoints, the fate of their app role, when the migration rule applies and
  where module records live; the decisions are dated entries at the top of `docs/design/decisions.md`.

## What landed

### Quick fixes
- `AuthorizationMatrix.PathFor(endpoint, services)` gives each route parameter the first sample value its constraints
  accept (resolved with `IInlineConstraintResolver` and checked with `IRouteConstraint.Match`), and names the parameter
  when none fits. `AuthorizationMatrixPathTests` covers ten constrained routes and that error.
- The generated README and `docs/data-handling.md` show `<Module>` examples when the sample module is left out.

### Delegated-only endpoints
- `RequirePermission(permission, userRole?, delegatedOnly: true)` builds Identity.Web's
  `ScopeOrAppPermissionAuthorizationRequirement` with the scope and no app permissions. Checked first: with no app
  permissions it refuses app-only tokens, so no requirement of our own is needed; `DelegatedOnlyPermissionTests` covers
  users, users with a role and services, and would catch a change in Identity.Web.
- The matrix and `AuthorizationPolicyTests` expect services to be refused; the operation description says users only.

### Upgrade readiness
- **Shipped migrations are never edited** (design rule in `design-template.md`, `CHANGELOG.md` header and AGENTS.md).
- **`CHANGELOG.md`** backfills the breaking changes since phase 7c, with migration notes. The phase 7c outbox recipe
  (renumber existing rows by `OccurredAt`, restart `OutboxSequence` after them) ran against the template's SQL
  container image: three rows, two unsent, renumbered 1–3 in the order they occurred, primary key and indexes created,
  next sequence value 4. Two findings while testing it: `EXEC (...)` doesn't take a function call in its string, so the
  restart goes through `sp_executesql`; and the Azure SQL image refuses `ChangeDatabase` (error 40508). The order in
  which `dotnet ef migrations add` scaffolds the steps was reproduced by hand, not scaffolded.
- **Module records**: `templates/module/src/Modules/ModuleName/.boring-module.json`, stamped at pack time by the same
  `StampTemplateProvenance` target (now batched over `TemplateProvenance` items), with `withExample` from a `switch`-generated
  symbol that replaces a quoted placeholder (first built with inner-template conditionals; FSG's second refresh
  found they left invalid JSON in the generated repository's copy of the module template). `eng/verify-template.sh` checks the record of every module it adds.

## Deferred

- Pre-authorizing a client registered in the same deployment (an `entra.bicep` output): with the identity-model switch.
- The upgrade script itself.
