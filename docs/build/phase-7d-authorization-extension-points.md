# Phase 7d — Authorization extension points

- **Date**: 2026-12-10
- **Status**: design approved; building.
- **Why**: porting the Fake Survey Generator (FSG) onto the starter
  ([retrospective](https://github.com/MarcelMichau/fake-survey-generator/blob/experiment/boring-starter/experiments/boring-starter/docs/retrospective.md))
  showed that `RequirePermission`, the authorization matrix and the test tokens couldn't express what a real project
  needed without editing building blocks. The worst case was FSG's M3 item 3: adding a role check as a separate policy
  made the audit endpoint stop enforcing the scope rule, and anonymous requests reached the audit trail. Issue #9
  (packaging the building blocks) agreed to add these extension points in template source first, as items 1–3 of its
  phase 1. The user approved the design in a grilling session (Q1–Q11); it's recorded as one dated entry at the top of
  `docs/design/decisions.md`, with `design-api-pipeline.md`, `design-testing.md` and `design-template.md` updated.
- **Done means**: every item below is built and tested, a generated project can use each one without editing a building
  block, the snapshot tests are updated, and `eng/verify-template.sh` passes.

## Plan

### 1. One explicit policy per endpoint (Q2)
- `RequirePermission` attaches one policy: `RequireAuthenticatedUser()`, Identity.Web's
  `ScopeOrAppPermissionAuthorizationRequirement`, and `UserRoleRequirement` when a role is given.
- It no longer relies on `DefaultPolicy`, which Identity.Web's endpoint metadata depends on. A regression test replaces
  the default policy with a plain authenticated one and runs the authorization matrix.

### 2. User roles (Q3, Q4, Q7, Q10, Q11)
- `RequirePermission(permission, userRole = null)`. Delegated callers (`scp` present, as `TokenActor` decides) need the
  scope and the role; app-only callers need only `<permission>.All`. No role requirement without a permission.
- `IModule.UserRoles => []`, named `<Module>.<Name>`. `entra.bicep` registers them as app roles with
  `allowedMemberTypes: ['User']` and IDs from `guid(…)`.
- Orders: `OrdersRoles.Auditor` on `GET /v1/orders/audit`. The module template generates `<ModuleName>.Auditor` the
  same way.
- Architecture tests: every audit endpoint requires a user role; every required role is declared by its module, is
  named `<Module>.<Name>`, and differs from every scope and `.All` app role.
- The OpenAPI operation description names the required role.
- Assigning users to a role is documented (portal and `az rest`), not automated: the deploy identity keeps
  `Application.ReadWrite.OwnedBy`.

### 3. Testing helpers (Q5, Q9)
- `TestCaller` record: `ObjectId`, `Scopes`, `AppRoles`, `UserRoles`, `Claims`; `TestCaller.User(...)`,
  `TestCaller.Service(...)`, extended with `with { … }`; a caller with both scopes and app roles is rejected.
- `TestTokens.Create(caller)` and `ApiFactory.CreateClient(caller)`; the existing shorthands stay.
- The authorization matrix builds its callers from the endpoint metadata and adds, for endpoints with a user role:
  scope without the role → 403, role without the scope → 403, scope and role → success. `RunAsync` takes an optional
  `arrangeAuthorizedCaller` hook for module-specific preconditions (extra claims, a registered user).

### 4. `dev-token.cs` (Q6, Q8)
- `--claim name=value`, repeatable, users only; `oid`, `sub`, `scp`, `roles`, `aud` and `iss` are rejected with a pointer
  to the right option.
- `--user-role`, repeatable, requires `--scope`, rejects `.All` values; sent through `user-jwts --role`.

### 5. Guard rails
- `eng/negative-checks.sh` proves the new architecture rules fail: an undeclared user role, and an audit endpoint
  without a role.

## Gaps we fill
- Identity.Web has no requirement for "delegated callers need this scope and this role", so `UserRoleRequirement` is
  ours.
