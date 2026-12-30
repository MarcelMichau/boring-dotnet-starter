# Architecture decision records

Each record explains why the template makes a particular choice. For current behaviour, start with the [architecture overview](../concepts/overview.md) or [decisions and defaults](../reference/defaults.md).

- **0001 to 0009** are consolidated records. Each gathers the implementation decisions of one area, made while the template was built, as a list of rules with their reasons. They have no Alternatives or Evidence sections; the corresponding concept page and the tests carry the detail.
- **0010 to 0027** were each tested by a spike: a small throwaway build that proved the decision against real Azure or real tooling before the template relied on it. Their code is in the repository's history up to commit `2129602`.
- **0028** records a comparison with MassTransit and the messaging changes it led to.

## By area

### Modules and composition

- [0008. Compose modules and jobs from explicit declarations](0008-compose-modules-and-jobs-from-explicit-declarations.md)
- [0015. Model expected failures as C# unions](0015-model-expected-failures-as-unions.md)
- [0026. Add modules with a generated item template and post actions](0026-add-modules-with-a-generated-item-template.md)

### Messaging and workflows

- [0001. Commit business changes and message state together](0001-commit-business-changes-and-message-state-together.md)
- [0016. Test messaging against the Service Bus emulator](0016-test-messaging-against-the-service-bus-emulator.md)
- [0019. Scale the Worker with KEDA Service Bus rules and managed identity](0019-scale-the-worker-with-keda-and-managed-identity.md)
- [0022. Run long workflows on a private Durable Task Scheduler](0022-run-workflows-on-durable-task-scheduler.md)
- [0028. Build messaging on the Service Bus SDK, not MassTransit](0028-build-messaging-on-the-service-bus-sdk.md)
- [0031. Number outbox rows with EF Core's HiLo generator](0031-number-outbox-rows-with-ef-core-hilo.md)
- [0032. Use one duplicate detection window locally and in Azure](0032-use-one-duplicate-detection-window.md)

### API and identity

- [0004. Compose API authorization and documentation from modules](0004-compose-api-authorization-and-documentation-from-modules.md)
- [0006. Preserve audit history and request semantics](0006-preserve-audit-history-and-request-semantics.md)
- [0013. Register Entra applications as Bicep templates in the AppHost](0013-register-entra-applications-as-bicep.md)
- [0018. Generate versioned OpenAPI 3.2 documents with ASP.NET Core and Scalar](0018-generate-versioned-openapi-with-aspnet-core.md)

### Configuration

- [0002. Bind configuration at the host boundary](0002-bind-configuration-at-the-host-boundary.md)

### Azure infrastructure and deployment

- [0003. Separate Azure provisioning from runtime access](0003-separate-azure-provisioning-from-runtime-access.md)
- [0007. Model platform constraints in the AppHost](0007-model-platform-constraints-in-the-apphost.md)
- [0010. Deploy from CI with `aspire deploy` and no cached state](0010-deploy-from-ci-without-cached-state.md)
- [0011. Declare the network in the AppHost, identical in dev and prod](0011-declare-the-network-in-the-apphost.md)
- [0012. Deploy as a managed identity with OIDC and conditioned RBAC](0012-deploy-as-a-managed-identity-with-oidc.md)
- [0014. Run migrations as a job from a deploy pipeline step](0014-run-migrations-as-a-job-before-rollout.md)
- [0020. Zone redundancy in prod, and Durable Task Scheduler on Consumption](0020-zone-redundancy-in-prod.md)
- [0025. Run smoke tests as one scheduled job inside the environment](0025-run-smoke-tests-as-one-scheduled-job.md)
- [0030. Name Azure resources with Cloud Adoption Framework abbreviations](0030-name-azure-resources-with-caf-abbreviations.md)
- [0033. Make the migrations identity the SQL administrator](0033-make-the-migrations-identity-the-sql-administrator.md)
- [0034. Run the smoke test as a deploy pipeline step](0034-run-the-smoke-test-as-a-pipeline-step.md)

### Observability

- [0021. Entra-only telemetry ingestion with unsampled logs](0021-entra-only-telemetry-ingestion-with-unsampled-logs.md)
- [0024. Deploy Azure Monitor dashboards with Grafana as Bicep](0024-deploy-grafana-dashboards-as-bicep.md)

### Testing and quality gates

- [0005. Enforce template decisions through build and CI](0005-enforce-template-decisions-through-build-and-ci.md)
- [0009. Test real composition and contracts](0009-test-real-composition-and-contracts.md)
- [0017. Share one SQL container per test assembly from a test AppHost](0017-share-one-sql-container-per-test-assembly.md)
- [0023. Check infrastructure with PSRule over the published ARM](0023-check-infrastructure-with-psrule.md)
- [0029. Fail restore on NuGet package vulnerabilities](0029-fail-restore-on-nuget-package-vulnerabilities.md)

### Tooling

- [0027. Write scripts as .NET file-based apps](0027-write-scripts-as-file-based-apps.md)
