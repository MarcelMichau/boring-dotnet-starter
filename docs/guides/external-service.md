---
description: Register an HTTP rates client with Aspire and use a loopback stub in system tests.
---
# Connect an external HTTP service

Register a read-only rates client for the Orders API. Use the default solution. The example origin is reserved for documentation. Use a loopback stub for tests and your provider's real HTTPS origin for live requests.

## 1. Declare the dependency

Add a top-level `ExternalServices` property to `src/Hosts/Acme.Shop.AppHost/appsettings.json`. Keep the existing settings.

```json
{
  "ExternalServices": {
    "rates": { "Url": "https://rates.example.org" }
  }
}
```

In `src/Modules/Orders/Acme.Shop.Orders/OrdersModule.cs`, add this member inside `OrdersModule`.

```csharp
public IReadOnlyList<ExternalHttpService> ExternalServices =>
    [new("rates", UseInApi: true)];
```

Only declare the callers that need it. A Worker consumer needs `UseInWorker: true` and a job needs its own declaration.

## 2. Register a typed client

Create `RatesClient.cs` beside `OrdersModule.cs`.

```csharp
namespace Acme.Shop.Orders;

internal sealed class RatesClient(HttpClient http)
{
    public Task<string> TodayAsync(CancellationToken ct) =>
        http.GetStringAsync(new Uri("today", UriKind.Relative), ct);
}
```

Inside `AddApi`, register the client.

```csharp
builder.Services.AddHttpClient<RatesClient>("rates",
    http => http.BaseAddress = new Uri("https+http://rates"));
```

Inject `RatesClient` into the handler that needs it and await `TodayAsync` with the request cancellation token. Aspire resolves `rates` to the declared origin. For provider writes, decide how to prevent retries from duplicating an operation.

## 3. Register a system test stub

The system test fixture requires a loopback stub for every declared service, even before you call the client. Create `tests/Acme.Shop.SystemTests/RatesStub.cs`. If you already implement `ConfigureStubs`, add only the new dictionary entry.

```csharp
using Microsoft.AspNetCore.Http;

namespace Acme.Shop.SystemTests;

public static partial class AppFixture
{
    static partial void ConfigureStubs(IDictionary<string, RequestDelegate> stubs)
    {
        stubs["rates"] = context => context.Request.Path == "/today"
            ? context.Response.WriteAsync("1.25", context.RequestAborted)
            : Results.NotFound().ExecuteAsync(context);
    }
}
```

## 4. Check the wiring

Run `dotnet test --project tests/Acme.Shop.SystemTests`. Startup should succeed without contacting the real provider. When you add a caller, assert it sees `1.25` for `GET /today`. Test a timeout too. If resolution fails, check that the service name matches across the declaration, configuration and base address.

For an authenticated provider, [configure the secret separately](manage-secrets.md). See **Timeouts and failures** in your generated `docs/external-services.md` to tune retries and map provider outages to 503.
