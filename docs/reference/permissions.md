# Permissions and roles

Check the token type and endpoint metadata together. See [identity and access](../concepts/identity.md) for token validation.

| Caller | Write an order | Read the Orders audit trail |
| --- | --- | --- |
| User | `Orders.Write` scope | `Orders.Audit.Read` scope and `Orders.Auditor` user role |
| Service | `Orders.Write.All` app role | `Orders.Audit.Read.All` app role |

## Authorization

- **Fallback policy = authenticated caller**; only health endpoints opt out.
- **Every endpoint declares a permission**: `.RequirePermission(OrdersPermissions.Write)`, satisfied by the matching scope `Orders.Write` (users) or app role `Orders.Write.All` (services).
- **One explicit policy per endpoint**: `RequirePermission` attaches a policy built from `RequireAuthenticatedUser()`, Identity.Web's `ScopeOrAppPermissionAuthorizationRequirement` and, if a user role is given, `UserRoleRequirement`. It doesn't rely on `DefaultPolicy` (which Identity.Web's endpoint metadata needs), so replacing the default policy, for example for a second issuer, can't drop the check. An architecture test replaces it with a policy that allows everyone and runs the denial cases from the [authorization matrix](tests.md).
- **User roles**: `.RequirePermission(OrdersPermissions.AuditRead, OrdersRoles.Auditor)`. Delegated callers (a token with `scp`, the same test as `TokenActor`) need the scope and the role; app-only callers still need only the `.All` app role. There's no role requirement without a permission. Gap filled: Identity.Web has no "scope and role" requirement for delegated callers, so `UserRoleRequirement` is ours.
- **Delegated-only endpoints**: `.RequirePermission(SurveysPermissions.Write, delegatedOnly: true)` admits only users with the scope (and the role, if one is given); a service gets an authorization 403 even with the `.All` app role, because the policy's `ScopeOrAppPermissionAuthorizationRequirement` lists no app permissions. The flag is on `RequiredPermissionMetadata`, so the authorization matrix expects services to be refused and the operation description says users only. Entra still registers the permission's app role (it comes from the module's permission list, not its endpoints); assigning it grants nothing on delegated-only endpoints.
- Each module owns its permission and role constants, which also feed the [Entra Bicep](entra.md); roles are listed in `IModule.UserRoles`.
- **Audit endpoints require the module's `Auditor` user role**: tenant-wide admin consent (for the docs client, or any client) grants a delegated scope to every user, so the scope alone doesn't limit who reads the audit trail.
- The OpenAPI operation description names a required user role and says when an endpoint is for users only; OAuth security requirements can't express app roles.
- **Architecture tests** (rules 8, 12 and 12a in [Testing](architecture-tests.md#layer-4--architecture-tests-starterarchitecturetests-archunitnet)): every mapped endpoint except health has a permission requirement; every user role an endpoint requires is declared by its module, is named `<Module>.<Name>` and differs from every scope and `.All` app role; every audit endpoint requires a user role.
- Resource-level checks happen in the handler and return a union case (`ForbiddenError` → 403).
