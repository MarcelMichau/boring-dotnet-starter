# S07 — Service Bus emulator fidelity

- **Date**: 2026-12-02
- **Outcome**: pass with the AppHost workaround
- **Versions**: .NET SDK 11.0.100, Aspire CLI and hosting 17.0.0, Azure.Messaging.ServiceBus 7.20.1, emulator 2.0.1, SQL Server 2022 image, WSLc 3.0.5.0, Bicep CLI 0.48.1

## What was tested

Ran the emulator with one topic and two SQL-filtered subscriptions from the same AppHost. Billing used a session processor and shipping used a regular receiver. Published the Azure form of the same model and compiled its Bicep without provisioning.

## Evidence

- `aspire doctor` selected WSLc 3.0.5.0 and reported seven checks passed.
- Microsoft documents `sys.Label` as the broker SQL property for `ServiceBusMessage.Subject`. An unqualified identifier is in the application-property scope. The user approved correcting the original `Subject IN (…)` expression, and the [messaging design](../../design/design-messaging.md#service-bus-topology) and [decisions summary](../../design/decisions.md) now use `sys.Label`. [Subscription filter examples](https://learn.microsoft.com/en-us/azure/service-bus-messaging/service-bus-filter-examples), [SQL filter syntax](https://learn.microsoft.com/en-us/azure/service-bus-messaging/service-bus-messaging-sql-filter).
- In the [released Aspire 17.0.0 implementation](https://github.com/microsoft/aspire/blob/v17.0.0/src/Aspire.Hosting.Azure.ServiceBus/AzureServiceBusRule.cs), `AzureServiceBusRule.FilterType` can select `SqlFilter`, but the rule exposes only `CorrelationFilter` as its filter payload. The emulator JSON serializer emits the `"Sql"` discriminator and a `CorrelationFilter` object, without a SQL expression. The provisioning conversion likewise sets the filter type without setting a SQL expression. Aspire documents [`WithConfigurationFile`](https://aspire.dev/integrations/cloud/azure/azure-service-bus/azure-service-bus-host/#configure-the-emulator-with-a-custom-json-file) as the emulator override.
- `aspire run --non-interactive --apphost spikes/S07-service-bus-emulator/S07.AppHost.csproj` exited successfully. The billing session observed `ordinary-1, ordinary-2, billing-replay, explicit-dead-letter, exhaust-delivery` in that order. Shipping received only the first two. Neither processor received the nonmatching subject or replay target. Sending the same `MessageId` twice yielded one delivery to each subscription.
- The DLQ receiver read and completed both entries. The explicit reason was `spike-rejection`. The second message was abandoned three times and reached the DLQ with `MaxDeliveryCountExceeded`.
- `aspire publish --non-interactive --apphost spikes/S07-service-bus-emulator/S07.AppHost.csproj --output-path <temporary-directory>` emitted two `$Default` SQL rules, one under each subscription. `az bicep build` produced ARM JSON with the expected expressions and rule paths. The spike did not check Azure control-plane application or delivery.

## Surprises / differences from the design docs

The documented `ReplayTo IS NULL` predicate matched messages whose application property was absent. Aspire's stock rule model lacks a SQL expression payload. The released C# [`WithConfiguration` callback](https://github.com/microsoft/aspire/blob/v17.0.0/src/Aspire.Hosting.Azure.ServiceBus/AzureServiceBusExtensions.cs) can add rules to the generated emulator JSON without a separate file. [`ConfigureInfrastructure`](https://aspire.dev/integrations/cloud/azure/customize-resources/) added the corresponding typed Azure rules. The AppHost shares the same filter strings between both hooks.

## Proposed design changes (needs user approval)

The user approved testing this approach. Use the built-in C# configuration callback and typed Azure provisioning hook when building the template. Validate rule application against Azure when deploying the messaging topology. The earlier approved `sys.Label` correction is recorded in the messaging design and decisions summary.

## Cleanup done

Stopped and disposed the AppHost. `wslc container ps -a` confirmed both spike containers were gone. Removed temporary publish output. No Azure resources were created.
