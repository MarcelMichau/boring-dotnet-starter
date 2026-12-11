# Phase 7d — Authorization extension points

- **Date**: 2026-12-10
- **Status**: built. `eng/verify-template.sh` passes every case; the template snapshots are updated.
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

## What landed

As planned below, with these findings and choices made while building:

- **Why the old check could vanish.** Identity.Web's `ScopeOrAppPermissionAuthorizationHandler` takes the values on the
  requirement first, then the endpoint's `IAuthRequiredScopeOrAppPermissionMetadata`, and **succeeds when neither is
  set**. `AddRequiredScopeOrAppPermissionAuthorization()` adds a valueless requirement to the default policy, so the
  scope check existed only while the default policy applied and the metadata was present. With the old
  `RequirePermission` and a default policy that allows everyone, `AuthorizationPolicyTests` sees anonymous requests
  reach the handlers (400 and 500 instead of 401); with the new one they're denied.
- **The handler is internal**, so `AddRequiredScopeOrAppPermissionAuthorization()` stays, to register it. Endpoints no
  longer carry Identity.Web's metadata, so the default policy's requirement passes trivially and the explicit
  per-endpoint policy does the enforcing. `RequireAuthorization(policy)` still adds an empty `[Authorize]`, so the
  default policy (authenticated caller) is combined in as before.
- `UserRoleRequirement` is its own handler (`AuthorizationHandler<T>` and `IAuthorizationRequirement`, run by ASP.NET
  Core's pass-through handler), so there's nothing to register. It reads `roles`, `role` (what `dotnet user-jwts
  --role` emits) and `ClaimTypes.Role`, the same names as Identity.Web's handler. `TokenActor.IsDelegated` is the one
  user-or-service test.
- The regression test checks denials only (anonymous, an unrelated scope, the scope as an app role, the scope without
  the role), so it needs no database and lives with the architecture tests. It passes vacuously in a template without
  modules.
- Matrix: the "role without the scope" caller is a delegated token with an unrelated scope plus the role, since Entra
  never issues a delegated token without `scp`. `AuthorizationMatrix.PathFor` is public so other tests can build paths
  the same way.
- `entra.bicep` builds each user role's id with `guid(apiUniqueName, 'userRole', string(role))`. PSRule for Azure
  1.47.0 evaluates the loop body once even when the array is empty, and `guid()` fails on the null element ("Hash must
  be finalized before the hash value is retrieved"), which broke the no-sample case. `string()` returns the same value
  for a real role, so the ids don't change.
- `TestTokens.Create` rejects `oid`, `sub`, `azp`, `scp`, `roles`, `aud` and `iss` in `Claims`.
- The generated README documents `--user-role`, `--claim` and the portal or `az rest` steps for assigning users and
  services to the API's roles. No real token was minted with `dev-token.cs` (that writes a signing key to the API's user
  secrets); its `--what-if` output and validation errors were checked.

## Plan

### 1. One explicit policy per endpoint (Q2)
- `RequirePermission` attaches one policy: `RequireAuthenticatedUser()`, Identity.Web's
  `ScopeOrAppPermissionAuthorizationRequirement`, and `UserRoleRequirement` when a role is given.
- It no longer relies on `DefaultPolicy`, which Identity.Web's endpoint metadata depends on. A regression test replaces
  the default policy with one that allows everyone and checks that every endpoint still denies callers without the
  permission (see What landed).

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
