---
description: Configure a provider credential for development, offline tests and Azure Key Vault.
---
# Manage a provider secret

Start with a [declared external service](external-service.md). Prefer a local stub for development and managed identity for providers that support it. Use this procedure when a provider requires an API key.

## 1. Declare which hosts need access

For the rates example change the service declaration in `OrdersModule.cs` to `new("rates", UseInApi: true, RequiresSecrets: true)`. This example assumes the provider accepts a bearer token. Append this options class to `RatesClient.cs`.

```csharp
internal sealed class RatesOptions
{
    public string ApiKey { get; set; } = "";
}
```

In `OrdersModule.cs`, import `Microsoft.Extensions.Options` and `System.Net.Http.Headers`. Replace the existing `AddHttpClient<RatesClient>` registration inside `AddApi` with the following.

```csharp
var requireKey = builder.Configuration.GetValue<bool>("ExternalSecrets:Enabled");
builder.Services.AddOptions<RatesOptions>()
    .BindConfiguration("Rates")
    .Validate(options => !requireKey || !string.IsNullOrWhiteSpace(options.ApiKey), "Rates:ApiKey is required.")
    .ValidateOnStart();

builder.Services.AddHttpClient<RatesClient>("rates", (services, http) =>
{
    http.BaseAddress = new Uri("https+http://rates");
    var key = services.GetRequiredService<IOptions<RatesOptions>>().Value.ApiKey;
    http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
});
```

The AppHost sets `ExternalSecrets:Enabled` for the hosts that need a provider key. Require the key only then: `dotnet build` also starts the API, to [write the OpenAPI document](../reference/api.md#openapi--scalar), and has no key.

Keep the value out of URLs, logs, source files, workflow variables and deployment state.

## 2. Separate local and Azure storage

- **Local development.** Use `dotnet user-secrets set --project src/Hosts/Acme.Shop.ServiceDefaults` with JSON supplied on standard input by your secret manager. The service defaults project has a different store from the API signing key. User secrets are unencrypted development files. Restart the consuming host.
- **Azure.** Provision the private Key Vault and grant the consuming identity access before rolling out code that requires the key. An authorised operator on the private network sets `Rates--ApiKey`. The provider maps it to `Rates:ApiKey`. Keep it outside `Runtime:`.

## 3. Check access and rotation

Without a key the API should fail startup under the AppHost with `Rates:ApiKey is required.` Keep tests offline by adding the following entry to both `ApiSettings` in `tests/Acme.Shop.Testing/TestTokens.cs` and `s_fakeWiring` in `tests/Acme.Shop.ArchitectureTests/TestHosts.cs`.

```csharp
["Rates:ApiKey"] = "stub-only",
```

[Run the tests](run-tests.md). When your caller makes a request, have the loopback stub check for `Bearer stub-only` without printing the header.

For rotation, load the replacement into the appropriate store, restart locally or deploy a new revision, verify a successful call, then retire the old key. Check the actual Azure role assignments after removing a caller. See **First paid provider** in the generated `docs/external-services.md` for the vault access scope.
