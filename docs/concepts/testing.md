# Testing strategy

Start with the smallest test that exercises the behaviour you care about. Move to the full AppHost when you need to verify how processes work together.

| Question | Test |
| --- | --- |
| Does a business rule hold? | [Unit](../reference/tests.md) |
| Does an endpoint persist the correct changes? | [Module integration](../reference/tests.md) |
| Does an event reach the Worker? | [System](../reference/tests.md) |
| Are dependencies and endpoint permissions valid? | [Architecture](../reference/architecture-tests.md) |
| Will the change break a client or a deployment? | [Contracts and infrastructure](../reference/verification.md) |

## Key decisions

- **Assertions**: MSTest's built-in `Assert` only.
- **Test doubles**: no mocking library. Hand-written fakes where needed, plus Microsoft's `FakeTimeProvider` and `FakeLogger`.
- **Architecture tests**: ArchUnitNET (+ Microsoft's BannedApiAnalyzers for API bans).
- **Infrastructure checks**: PSRule for Azure on the generated Bicep, with the Well-Architected rules, as a blocking CI gate. Re-evaluate it if it ever produces false positives that Aspire configuration can't address.
- **Load testing**: later (Azure Load Testing when added).

## Principles

- **Real dependencies over test doubles for infrastructure.** EF Core's own guidance: test against the production database system rather than the in-memory provider or SQLite. Locally that is the Azure SQL Database container (`mcr.microsoft.com/mssql/azure-sql-db-server`), the closest local match to Azure SQL, and it runs natively on x64 and ARM64. One pin in `Starter.AppHost/Infrastructure/SqlContainerImage.cs` covers the app database, the Service Bus emulator's SQL sidecar and the test AppHost (linked into it as a source file). The image is in public preview and publishes only `latest`, so it is pinned to the multi-architecture index digest; to update, copy the top-level digest from `docker buildx imagetools inspect mcr.microsoft.com/mssql/azure-sql-db-server:latest`. The emulator keeps its own SQL container without a data volume rather than sharing the app's: on a restart it issues an `ALTER DATABASE` against its existing databases that the Azure SQL Database engine rejects (error 5008), so it must start empty each time. The in-memory provider is not used anywhere.
- **No test doubles for our own code paths that matter** (auth, validation, ProblemDetails, outbox): integration tests run the real API pipeline in-process.
- **Doubles only at the edges we don't own**: time and logging, via Microsoft packages.
- **Aspire is the container orchestrator for tests too** (no Testcontainers): focused tests start just the containers they need with `DistributedApplicationTestingBuilder`; system tests start the whole AppHost.
- **Every rule in the architecture docs that can be checked automatically has a test.**

## Related decisions

- [ADR 0009: Test real composition and contracts](../adr/0009-test-real-composition-and-contracts.md)
- [ADR 0016: Test messaging against the Service Bus emulator](../adr/0016-test-messaging-against-the-service-bus-emulator.md)
- [ADR 0017: Share one SQL container per test assembly from a test AppHost](../adr/0017-share-one-sql-container-per-test-assembly.md)
- [ADR 0023: Check infrastructure with PSRule over the published ARM](../adr/0023-check-infrastructure-with-psrule.md)
