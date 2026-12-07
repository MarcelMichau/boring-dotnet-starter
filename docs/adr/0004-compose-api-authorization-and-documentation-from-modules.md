# Compose API authorization and documentation from modules

The module permission mapping feeds API policies, OpenAPI and Entra. The app role adds .All because Entra rejects a role and a delegated scope with the same value. The tenant accepts the configured application ID URI for v2 access tokens, whose audience is the API client ID.

Scalar is a public SPA using authorization code with PKCE and one /scalar/ callback for every API version. The callback uses the app name and environment domain to avoid a deployment cycle between the API and the registration. Graph pre-authorization runs separately because a scope cannot be pre-authorized during its creation. The second write repeats the scopes and token version because Graph replaces the API block. Deterministic scope and role IDs preserve grants across deploys.

ASP.NET Core generates OpenAPI and Asp.Versioning supplies the names for runtime and build-time generation. This avoids coupling the generator to the older OpenAPI.NET model from Asp.Versioning.OpenApi, which the AV0030 rule expects. Locally the token script uses the API’s user-secrets signing key and passes disposable settings to user-jwts so minting a token cannot rewrite tracked configuration.

See [API pipeline design](../design/design-api-pipeline.md), [S04](../spikes/results/S04-entra-bicep.md), and [S09](../spikes/results/S09-openapi.md).
