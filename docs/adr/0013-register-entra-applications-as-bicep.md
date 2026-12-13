# 0013. Register Entra applications as Bicep templates in the AppHost

- **Status:** Accepted
- **Date:** 2026-12-02
- **Related:** [API pipeline: Entra app registrations](../architecture/api-pipeline.md), [ADR 0004](0004-compose-api-authorization-and-documentation-from-modules.md)

## Context

The API's app registration, its scopes and app roles, and the dev docs client must be infrastructure as code. They must be deployed by `aspire deploy` as the deploy identity, which holds only `Application.ReadWrite.OwnedBy`. The scopes and roles come from the modules' permission constants in C#.

## Decision

- Use single-file Bicep templates with the Microsoft Graph Bicep extension declared inline (`br:mcr.microsoft.com/bicep/extensions/microsoftgraph/v1.0:1.0.0`). Add them to the AppHost with `AddBicepTemplate`. There are two templates: `entra` and `entra-preauth`.
- Each permission yields a scope `<Permission>` and an app role `<Permission>.All`, mapped in one helper shared by the AppHost and `RequirePermission`.
- The application ID URI is `api://<uniqueName>` with `requestedAccessTokenVersion: 2`. The `audience` output is the API's **client ID**, because v2 tokens carry it as `aud`.
- Build the docs client's SPA redirect from the Container Apps environment's default domain and the API's resource name. Don't use `api.GetEndpoint(...)`.
- Pre-authorize clients in the separate `entra-preauth` template, after the scopes exist.
- Pass list values as JSON strings that the template reads with `json()`, so `aspire publish` output compiles.
- The deploy workflow retries `aspire deploy` once after a short wait. `teardown.cs` deletes and purges registrations by `uniqueName`.

## Alternatives considered

- **Create the registrations in `bootstrap.cs`** with the Graph SDK and pass their IDs to the AppHost as parameters. This works but gives up infrastructure as code for the app's identity.

## Consequences

Each of these constraints shaped the decision:

- Entra rejects a scope and an app role with the same value (`DuplicateValue`), hence the `.All` suffix.
- A scope can't be pre-authorized in the request that adds it, hence the second template. The extension updates only the properties a template declares, so the second pass leaves identifier URIs and app roles intact.
- An `EndpointReference` passed to a template that the API depends on deadlocks `aspire deploy`. The pipeline hangs with no error.
- `aspire publish` writes only the template file, not Bicep modules it references, and writes non-string parameters as `''`. Published Bicep must compile for PSRule, so the templates are single files with string parameters.
- The first creation of a service principal can fail under Entra replication lag. Every resource is idempotent by `uniqueName`, so one retry is enough.
- Resource group deletion and `aspire destroy` leave app registrations behind. A deleted application stays in the recycle bin for 30 days and blocks its `uniqueName` unless purged.

## Evidence

Spike S04 (2026-12-02), on Aspire 17.0.0, Graph extension 1.0.0 and Microsoft.Identity.Web 4.18.0. The deploy identity created both applications. A redeploy added a scope and app role while existing IDs stayed stable, because they are derived with `guid()`. The tenant's App ID URI policy accepted `api://<uniqueName>` for v2 tokens. A token for the URI was accepted and an anonymous call got 401. The end-to-end Azure verification on 2026-12-08 confirmed user scopes and service app roles, with the expected 401 and 403 responses, in dev and prod. An interactive Scalar sign-in in a browser hasn't been exercised.

The spike code was in `spikes/S04-entra-bicep` and `.github/workflows/spike-04-entra.yml` up to commit `2129602`.
