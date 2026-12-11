# FSG comparison against the refreshed starter

The earlier React and SQL spike used starter `d488c3ae8eac4b41fde3eeca5144acb45048461b`. This refresh uses starter `471e07f94922cd04ad26f8782b06781d7a1d0424` and keeps FSG pinned at `d29f50a03cf8a9e01aab4528fb15184069ba5d77` to isolate the template changes.

## What changed

- The starter now derives integration-event serialization, Service Bus topology and Worker dispatch from the module catalog's messaging declarations. The original overlay fails to build because it still calls `AddIntegrationEvent`. The refreshed overlay declares `SurveyCreatedV1` in `SurveysModule.Messaging.Publications` with its existing source-generated metadata. It keeps the existing in-process domain handler and the same event contract and payload.
- Worker jobs now come from typed declarations shared across the Worker and AppHost. The FSG spike adds no custom jobs or subscriptions. The generated hosts and architecture checks exercise composition. Azure jobs and broker delivery are outside this spike.
- Host creation and test composition changed. Comment cleanup and template verification changes also affect the generated solution. The generated OpenAPI document is byte-identical across the two baselines. The survey migration operations also match, with a new generated migration timestamp.
- The imported domain, value object, HTTP feature handlers, React components and SystemOne adapter use the same spike source. The previous result remains a baseline for those behaviors. Use the refreshed scaffold to compare startup, messaging and job composition.

## Reproduce

Use a clean FSG checkout at the pinned commit and pass a checkout or source archive of the refreshed starter as the optional third runner argument. The runner packs that template and takes its module registration script from the same source.

```bash
bash spikes/fsg-template-fit/run.sh /path/to/pinned-fsg ui /path/to/refreshed-starter
```

To run the database tests and browser smoke on ARM64, select the Azure SQL Database container that FSG pins in commit `99ae1bd1`. The override applies to the generated SQL test AppHost. The default remains the starter's SQL Server fixture. [Microsoft's Azure SQL Database container quickstart](https://learn.microsoft.com/azure/azure-sql/database/azure-sql-database-container-quickstart?view=azuresql).

```bash
FSG_SPIKE_SQL_ENGINE=azure-sql bash spikes/fsg-template-fit/run.sh /path/to/pinned-fsg ui-sql /path/to/refreshed-starter
```

See the [React and analysis spike](fsg-ui-and-analysis.md) for the browser prerequisites and fixture boundaries.

## Verification

The [native x64 run](t3-thread://v2/f9915cdb-40e2-414c-9ff1-1835d0afdb16/mcp:launch:f826e18751cb3b0f9585c1bc82047f477d961e87b9fcfe03d74aace0af990329) passed all 81 .NET tests, including 14 SQL integration tests, and all 166 React tests. Chromium passed the SQL-backed workflow. The tests confirmed the declared `SurveyCreatedV1` payload persisted, a replay produced one outbox row in total, and rejected writes produced none. The initial tool restore on x64 encountered a package command mismatch. A serial restore succeeded, and the .NET and browser checks completed.

The ARM64 run also passed all 81 .NET tests, all 166 React tests, and the SQL-backed Chromium workflow using FSG's pinned Azure SQL Database image. Docker used the native `linux/arm64` image and removed both test containers. The Vite build reported a bundle-size warning in both runs. The analysis fixture still supplies deterministic SystemOne responses, and the browser uses test JWTs.
