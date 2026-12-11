# FSG React and survey analysis portability

The spike generates SurveyFit from Boring .NET Starter and attaches the React client from Fake Survey Generator (FSG) at `d29f50a03cf8a9e01aab4528fb15184069ba5d77`. It builds on the [registration and survey slice](fsg-http-slice.md). The template and FSG source checkouts are inputs to the spike.

## What carried over

- The React pages, forms, result and list components, TanStack Query session and cache logic, and the analysis-warning acknowledgement flow. A browser transport maps the existing FSG client calls to `/v1/surveys`, projects the starter's detail and list payloads, and supplies idempotency keys. The original FSG health/version API has no equivalent in this probe, so the footer shows the UI version.
- Results use the creation timestamp persisted on the scaffolded Survey aggregate. The transport reads the owned survey's ETag immediately before a conditional delete. This fits the immutable surveys in the spike. An editable version would need to keep the version the user reviewed. The list currently transfers each survey's options and derives the winning option in the browser.
- FSG's SystemOne request, question definitions, warning thresholds, typed client, response buffering, and Entra token provider. The port adapts the result to a local C# union and uses the generated application's validation, serialization, permission, timeout and ProblemDetails conventions. It omits Foundry response bodies from logs.
- A dev-only browser identity shim supplies short-lived test JWTs and a synthetic profile. The existing Auth0 configuration remains in the imported client. A real browser-to-API identity provider and a trusted registration profile source are separate integration work.

## Hosting and timeout findings

The template's global HTTP client resilience and 30-second API deadline need endpoint-specific treatment for FSG. The imported typed client replaces the default pipeline, disables retries of the provider POST, and keeps FSG's 55-second attempt and 60-second total provider defaults. Rather than binding the entire .NET 11 resilience object, which caused the configuration generator to emit experimental retry-budget API references, this spike uses fixed values. The analysis endpoint applies a 58-second deadline to leave time within the starter's 60-second idempotency lease. The shorter endpoint deadline also bounds token acquisition. This probe does not measure timeout behavior under live provider latency. [ASP.NET Core request timeouts](https://learn.microsoft.com/en-us/aspnet/core/performance/timeouts), [.NET HTTP resilience](https://learn.microsoft.com/en-us/dotnet/core/resilience/http-resilience?tabs=dotnet-cli).

Foundry documents the same `/providers/microsoft/v1/systemone` route for Decision 1.1. The spike retains FSG's deployment setting and Decision-1 thresholds. A model upgrade would require checking calibration with actual model responses. [Microsoft Foundry Decision 1.1](https://learn.microsoft.com/azure/foundry/foundry-models/how-to/use-foundry-models-microsoft-decision).

## Reproduce

Use the pinned FSG checkout, this repository's .NET SDK, Node.js 24 and npm. The client uses the pinned Playwright version. Install its Chromium with `npx playwright install chromium` from the generated `client` directory if needed.

```bash
bash spikes/fsg-template-fit/run.sh /absolute/path/to/pinned-fsg-checkout ui
```

The runner scaffolds a scratch app, generates the migration, builds the backend and UI, runs their existing tests and exercises the workflow in Chromium. Portable `ui` mode runs the real analysis endpoint, JWT and scope checks, FSG's imported analyzer and HTTP client pipeline against a deterministic SystemOne response. Browser CRUD fixtures and a minimal per-request idempotency store stand in for SQL. `ui-sql` uses the same browser check against Kestrel and a disposable SQL Server, including a second caller's owner isolation check. The SystemOne response is deterministic in both modes. Neither mode needs Azure resources.

## Verification

Template baseline `d488c3ae8eac4b41fde3eeca5144acb45048461b`. The current template requires explicit EF configuration registration and startup validation of bound options. The spike registers Survey and User mappings before applying rowversion conventions and uses a generated analysis options validator.

The local ARM64 build passed with zero .NET warnings or errors. EF generated the Survey migration with `CreatedOn`, the owner foreign key and rowversion. The generated solution passed 12 module, 46 architecture and 9 contract cases. The React build succeeded with Vite's bundle-size warning, and all 166 existing UI tests passed.

The Chromium smoke check covers registration, analysis warnings and acknowledgement, create, detail refresh, list, conditional delete, cache removal and sign-out. It also checks that the real analysis endpoint rejects a read-only token and an oversized request, and maps a simulated provider failure to a 503 response.

The [native x64 run](t3-thread://v2/f9915cdb-40e2-414c-9ff1-1835d0afdb16/mcp:launch:b538a4d0ff72964bc7532bf8fe27251c530a4f9c294075d5d97b1e09b7ddb429) passed all 81 .NET cases, including 14 integration cases against SQL Server 2022 CU28 (`16.0.4325.4`), and all 166 React tests. The Chromium smoke passed against the real API and SQL Server, including a second user's owner isolation. The first smoke run caught a wrong assertion. For a survey of 30 respondents with 20 preferred votes for Vim and none for Emacs, FSG assigns 20 votes to Vim, zero to Emacs and leaves 10 unassigned. The smoke now checks that behavior directly.

This establishes that the existing React workflow and the SystemOne adapter can run on the scaffold with FSG's vote behavior preserved. The test used locally issued JWTs and a deterministic SystemOne response. Live Foundry and the production sign-in and account migration remain unverified.
