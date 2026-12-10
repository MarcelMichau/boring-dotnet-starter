# Phase 7c — Messaging robustness

- **Date**: 2026-12-10
- **Why**: a comparison of the template's outbox, inbox and dispatcher with MassTransit
  (`docs/research/masstransit-comparison.md`) found four gaps, all about failures over time: no delayed redelivery,
  one unsendable row stalling a module's outbox, send order depending on the API replicas' clocks, and a relay that
  retried every second. The user approved items 1–4 of that note after a grilling session (Q1–Q21), reworking settled
  messaging decisions. They're recorded as one dated entry at the top of `docs/design/decisions.md`, with
  `design-messaging.md` updated.
- **Done means**: every item is built, tested and documented; the snapshot tests are updated; `eng/verify-template.sh`
  passes.
- **Base**: first built on a stale local `main`, then rebased onto PR #8 (module messaging declarations, the comment
  purge, phase 8 fixes). The rebase removed every source comment the branch added, as the comment lint requires; their
  rationale is in ADR 0001 and in this note.

## What landed

### 1. Write-time checks (Q2–Q4)
- `Outbox.AddAsync` throws `ArgumentException` when the ordering key is empty or longer than 128 characters (Service
  Bus's `SessionId` limit), or the payload is over 192 KB as UTF-8. The request fails inside its own transaction.
- One fixed limit everywhere: dev (Standard) and the emulator take 256 KB per message, prod (Premium) 1 MB; the rest is
  headroom for properties.
- `OrderingKey` is `nvarchar(128)`. A key over 128 characters used to throw inside the relay, which then retried the
  row forever.

### 2. Sequence order (Q1, Q5, Q6)
- `OutboxMessages.SequenceNumber` (`bigint`) is the clustered primary key; `Id` (Guid v7, the `MessageId`) has a unique
  index. The relay reads `WHERE SentAt IS NULL ORDER BY SequenceNumber` through a filtered index.
- The number comes from a per-module `OutboxSequence`, read by `Outbox.AddAsync` when the row is added. So
  `Outbox.Add` became `AddAsync`, and `OrderPlacedPublisher` returns its task.
- The initial migrations of Orders and of the `boring-module` template were edited in place (the template is
  unpublished), with their designer files and snapshots.

### 3. Relay backoff (Q7)
- `RelayBackoff`: the poll interval, doubling per failure in a row, capped at 1 minute, reset after a successful batch.
- The relay catches a failed batch (and a failed backlog measurement) inside the locked loop, so it keeps the module's
  lock while it waits. Failures to take or check the lock keep the old path: release, wait the poll interval, compete
  again.

### 4. Delayed redelivery (Q8–Q18)
- `SettlementPolicy.Decide` (pure) maps the dispatch outcome, or an exception that outlasted the in-process retries, to
  `union Settlement(Complete, ScheduleRedelivery, AbandonAfter, DeadLetter)`. `SubscriptionProcessors` carries it out
  and creates one sender per consumed topic for the copies.
- Unordered: schedule `TargetedCopy.For(message, subscription, redeliveryCount + 1)` after
  `Messaging:RedeliveryIntervals[redeliveryCount]` (default 1, 5, 15 minutes), then complete the original. When the
  list runs out, dead-letter as `retries-exhausted` with the last failure, cut to 1,024 characters. If scheduling
  fails, abandon.
- Ordered: wait `min(2^DeliveryCount s, 60 s)` while holding the session (cancelled on shutdown), then abandon.
- `RetryLater(Reason, After?)`: `After` replaces the next interval, still counting as a redelivery; on ordered
  subscriptions it's the wait, capped at 60 s.
- `ReplayTo` → `DeliverTo`; new `RedeliveryCount`. `TargetedCopy` replaces `DeadLetterReplay.Copy`; a replay passes no
  count, so the copy drops it.
- `Messaging:RedeliveryIntervals` is validated on start (1–10 entries, each 1 s to 1 day) by a validator that wraps the
  source-generated attribute validator.
- The processors keep PR #8's composition: they read the subscriptions from `IntegrationEventRegistry` and dispatch by
  consuming module; the copy's `DeliverTo` is the subscription name, which the filter matches.
- Telemetry: counter `starter.messaging.settled{module, subject, settlement}`, an information log per scheduled
  redelivery, and `starter.messaging.settlement` on the Service Bus SDK's processing span.

### Docs
- `design-messaging.md` (v4), `decisions.md`, ADR 0001, `design-observability.md`, the generated `docs/runbooks.md`
  (Outbox stuck, Dead letters, Dead-letter replay) and the research note's Outcome section.

## Choices inside the agreed design
- **A sequence, not an identity (Q5 as built).** Checking the SQL EF sends showed that several outbox rows from one
  `SaveChanges` go into a single `MERGE`, even with the `OUTPUT` clause turned off, and SQL Server doesn't guarantee
  identity order in a `MERGE`. Taking `NEXT VALUE FOR` when each row is added gives Add order inside a transaction and,
  for one aggregate, commit order across transactions. Approved during the build.
- **`NEXT VALUE FOR` through a plain `DbCommand`.** `SqlQueryRaw` wraps the query in a subquery, where SQL Server
  doesn't allow sequences. The command joins the context's current transaction if there is one. `app_runtime` already
  has `UPDATE` on each module schema, which sequences need.
- **The settlement span tag goes on the Service Bus SDK's processing span** (`Activity.Current` in the processor's
  handler), because the dispatcher's consumer span has ended by the time the message is settled. With Azure SDK
  tracing off it's a no-op; the counter still records it.
- **One copy helper.** `TargetedCopy.For` serves the replay job and redelivery, so both keep `OriginalMessageId`
  (the inbox key) the same way.

## Findings
- EF Core 11 on SQL Server inserts several rows into one table as a single `MERGE ... OUTPUT INTO @inserted`, also
  with `UseSqlOutputClause(false)`.
- `NEXT VALUE FOR` isn't allowed in subqueries, so `Database.SqlQueryRaw<long>` can't read a sequence.
- The Service Bus emulator supports scheduled messages (`ScheduleMessageAsync`); the redelivery system tests run on it.
- Verify 33 and later fail the build without a declared sponsorship (SponsorCheck SC021); S17 already pins 28.12.0.

## Verification
- Unit: `SettlementPolicyTests` (every branch, the `After` override and both caps), `TargetedCopyTests`,
  `MessagingOptionsTests`, `RelayBackoffTests`, `OutboxTests` (the three rejections).
- SQL integration (`OutboxRelayTests`): commit order despite skewed `OccurredAt`; several events in one transaction
  numbered in Add order through the real `Outbox`; backoff doubling while the lock stays held (`FakeTimeProvider`);
  failed sends still record `LastError`.
- Emulator (`OrderRedeliveryTests`, sample module only): `RetryLater` twice → two scheduled copies → handled once with
  one inbox row; `RetryLater` every time → `retries-exhausted` dead letter → the replay job → redelivered again (count
  reset) → handled once. The Worker is stopped and a test host runs the real processors with a scripted handler.
- The template's topology has no session subscription and the emulator can't add one at runtime, so the ordered path
  is covered by the policy's unit tests only.
- `eng/verify-template.sh` on the rebased branch with SDK 11.0.101, all eight cases: builds with warnings as errors,
  and every test passed (default 216, no-sample 116, no-workflows 212, no-ci 216, minimal 116, skip-restore 216,
  modules 139, orders-modules 228). In Orders and in the generated Billing and
  Inventory modules, `dotnet ef migrations has-pending-model-changes` reports none, which checks the hand-edited
  module-template migrations. `VERIFY_INFRA=1` (PSRule, actionlint, `aspire publish`) and template CI on GitHub
  weren't run.
- Packages: every package and local tool moved to its latest release in the same branch (a recorded exception to the
  two-week rule, approved 2026-12-10 while the template is in early development; revisit before the first release) for
  the .NET 11.0.1 security release. `Microsoft.Bcl.Cryptography` is pinned to 11.0.1 because Aspire's EF Core
  integration still brings in 11.0.0 (GHSA-jhxf-6qff-p2jg). `global.json` requires SDK 11.0.101. NuGet audit is clean.
- The comment lint passes against `main`'s baseline, which only shrank.
- Phase 8's Azure runs predate this phase; the reworked messaging hasn't run in Azure yet.

## Deferred
- Inbox retention (item 5 of the research note) stays out until a high-volume module needs it.
- An emulator test of an ordered subscription would need a session subscription in the topology.
