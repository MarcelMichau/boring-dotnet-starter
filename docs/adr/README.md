# Architecture decision records

Each record explains one decision: the context that forced it, what was decided, the alternatives that lost, the consequences we accept, and the evidence behind it.

- **0001 to 0009** are consolidated records. Each gathers the implementation decisions of one area, made while the template was built, as a list of rules with their reasons. They have no Alternatives or Evidence sections; the area's architecture document and the tests carry the detail.
- **0010 to 0027** were each tested by a spike: a small throwaway build that proved the decision against real Azure or real tooling before the template relied on it. Their code is in the repository's history up to commit `2129602`.
- **0028** records a comparison with MassTransit and the messaging changes it led to.

For what the template does today, area by area, read the [architecture overview](../architecture/overview.md). Come here for the *why*.

## By area

**Modules and composition**
- [0008. Compose modules and jobs from explicit declarations](0008-compose-modules-and-jobs-from-explicit-declarations.md)
- [0015. Model expected failures as C# unions](0015-model-expected-failures-as-unions.md)
- [0026. Add modules with a generated item template and post actions](0026-add-modules-with-a-generated-item-template.md)

**Messaging and workflows**
- [0001. Commit business changes and message state together](0001-commit-business-changes-and-message-state-together.md)
- [0016. Test messaging against the Service Bus emulator](0016-test-messaging-against-the-service-bus-emulator.md)
- [0019. Scale the Worker with KEDA Service Bus rules and managed identity](0019-scale-the-worker-with-keda-and-managed-identity.md)
- [0022. Run long workflows on a private Durable Task Scheduler](0022-run-workflows-on-durable-task-scheduler.md)
- [0028. Build messaging on the Service Bus SDK, not MassTransit](0028-build-messaging-on-the-service-bus-sdk.md)

**API and identity**
- [0004. Compose API authorization and documentation from modules](0004-compose-api-authorization-and-documentation-from-modules.md)
- [0006. Preserve audit history and request semantics](0006-preserve-audit-history-and-request-semantics.md)
- [0013. Register Entra applications as Bicep templates in the AppHost](0013-register-entra-applications-as-bicep.md)
- [0018. Generate versioned OpenAPI 3.2 documents with ASP.NET Core and Scalar](0018-generate-versioned-openapi-with-aspnet-core.md)

**Configuration**
- [0002. Bind configuration at the host boundary](0002-bind-configuration-at-the-host-boundary.md)

**Azure infrastructure and deployment**
- [0003. Separate Azure provisioning from runtime access](0003-separate-azure-provisioning-from-runtime-access.md)
- [0007. Model platform constraints in the AppHost](0007-model-platform-constraints-in-the-apphost.md)
- [0010. Deploy from CI with `aspire deploy` and no cached state](0010-deploy-from-ci-without-cached-state.md)
- [0011. Declare the network in the AppHost, identical in dev and prod](0011-declare-the-network-in-the-apphost.md)
- [0012. Deploy as a managed identity with OIDC and conditioned RBAC](0012-deploy-as-a-managed-identity-with-oidc.md)
- [0014. Run migrations as a job from a deploy pipeline step](0014-run-migrations-as-a-job-before-rollout.md)
- [0020. Zone redundancy in prod, and Durable Task Scheduler on Consumption](0020-zone-redundancy-in-prod.md)
- [0025. Run smoke tests as one scheduled job inside the environment](0025-run-smoke-tests-as-one-scheduled-job.md)

**Observability**
- [0021. Entra-only telemetry ingestion with unsampled logs](0021-entra-only-telemetry-ingestion-with-unsampled-logs.md)
- [0024. Deploy Azure Monitor dashboards with Grafana as Bicep](0024-deploy-grafana-dashboards-as-bicep.md)

**Testing and quality gates**
- [0005. Enforce template decisions through build and CI](0005-enforce-template-decisions-through-build-and-ci.md)
- [0009. Test real composition and contracts](0009-test-real-composition-and-contracts.md)
- [0017. Share one SQL container per test assembly from a test AppHost](0017-share-one-sql-container-per-test-assembly.md)
- [0023. Check infrastructure with PSRule over the published ARM](0023-check-infrastructure-with-psrule.md)

**Tooling**
- [0027. Write scripts as .NET file-based apps](0027-write-scripts-as-file-based-apps.md)

## Writing a new record

Copy the shape of a record from 0010 onwards and give it the next number. Use this structure:

```markdown
# NNNN. Decision as a short imperative sentence

- **Status:** Proposed | Accepted | Superseded by [NNNN](...)
- **Date:** YYYY-MM-DD
- **Related:** links to architecture docs and other records

## Context
## Decision
## Alternatives considered
## Consequences
## Evidence
```

Never rewrite an accepted record's decision. If a decision changes, write a new record and mark the old one superseded. Keep records free of build-phase or work-item references: they describe the system, not the project plan. Source comments that explain lasting rationale belong in a record, not in the code ([Contributing](../contributing.md#source-comments)).
