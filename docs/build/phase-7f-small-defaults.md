# Phase 7f — Small defaults and hooks

- **Date**: 2026-12-11
- **Status**: built; the template snapshots are updated. `VERIFY_INFRA=1 eng/verify-template.sh` passed 7 of 8 cases
  locally; `orders-modules` failed twice, only on test startup (the system tests' AppHost timing out, then a SQL test
  database failing to start), the known CI flake that the next change addresses.
- **Why**: issue #9's phase 1 item 4, the small changes the Fake Survey Generator (FSG) port needed in building blocks
  and scripts (its [retrospective](https://github.com/MarcelMichau/fake-survey-generator/blob/experiment/boring-starter/experiments/boring-starter/docs/retrospective.md),
  item 6, and the issue's table). The user chose the shape of the authentication hook, the pre-authorized clients and
  strict numbers in three questions; the decision is a dated entry at the top of `docs/design/decisions.md`, with
  `design-api-pipeline.md`, `design-template.md` and `design-environments.md` updated.
- **Done means**: each item below is built and tested or documented, a generated project can use each hook without
  editing a building block, the snapshots are updated, and `eng/verify-template.sh` passes.

## What landed

- **Authentication hook**: `AddApiPlatform(configureAuthentication)` runs an `Action<AuthenticationBuilder>` after the
  default scheme. `AuthenticationHookTests` (architecture tests, on a test server) adds a second issuer and a policy
  scheme that forwards by issuer, and checks that `RequirePermission` admits and denies callers of both issuers and
  still rejects anonymous ones; without the hook call, the second-issuer cases fail. The generated README describes it.
- **Docs authority**: `Api:Docs:OAuth:Authority` (an absolute `https` URL, checked at startup) replaces the
  `AzureAd:Instance` plus tenant authority for Scalar's sign-in; the tenant isn't needed when it's set. Two API docs
  tests cover the URLs and the startup failure.
- **Strict numbers**: `JsonNumberHandling.Strict` on the API's JSON options. `openapi/v1.json` lost its eight
  `integer | string` and `number | string` schemas. `PlaceOrder_NumberSentAsString_Returns400` fails with the web
  default and passes with strict handling.
- **Idempotency lease**: `IdempotencyEndpoints.Lease` (60 s), used by `SqlIdempotencyStore`. No new test: the value and
  behaviour are unchanged.
- **Pre-authorized clients**: the AppHost reads `Entra:Environments:<Dev|Prod>:PreAuthorizedClients` (`{ AppId,
  Scopes }`), keyed by environment in `appsettings.json` like `SharedSettings:Environments`, so the values are
  committed and reach a CI deploy. It rejects an app ID that isn't a GUID and scopes no module declares.
  `entra-preauth.bicep` builds `preAuthorizedApplications` with `map()` (no copy loops, which PSRule evaluates even when
  empty, see phase 7d) from the docs client (every scope) and the configured clients (their scopes), and runs whenever
  there's either, prod included. `eng/verify-template.sh` (`VERIFY_INFRA=1`) publishes prod with a configured client
  when the Orders module is present and PSRule analyses it; `eng/negative-checks.sh` 19 checks the unknown-scope error.
  The configuration class needs settable properties: with `init` the binder left `AppId` empty.
- **`bootstrap.cs` role names**: a real run (and `--check-roles`) reads each role's name from its role definition,
  falling back to the built-in table on an error; `--what-if` uses only the table, so it needs no Azure sign-in. Checked
  read-only against a subscription: `a97b65f3-…` resolves to Cognitive Services User, the role FSG saw as a GUID.
  Resource providers needed no change: the script already derives them from the published Bicep (FSG deployed from a
  workstation without running it).
- **Documented**: the generated README explains binding resilience settings through your own options class (binding
  `HttpStandardResilienceOptions` fails the build with `EXTEXP0001` from its experimental retry budget, checked with
  the configuration binding generator) and the Aspire parameter name rule (letters, digits, hyphens;
  `AddParameterFromConfiguration` for a `Parameters__snake_case` variable).

## Found, fixed afterwards

- `deploy-environment.yml` passed only `Parameters__dev_allowed_ips` from the GitHub Environment to `aspire deploy`, so
  the other `Parameters__*` variables the generated README lists (`alert_emails`, `sql_vcores` and the rest) didn't
  reach a CI deploy. Its first step now copies every `Parameters__*` variable the environment has into the job's
  environment (`toJSON(vars)` through `jq`, in `GITHUB_ENV`'s multi-line form); unset ones stay unset, so the AppHost's
  defaults apply.
