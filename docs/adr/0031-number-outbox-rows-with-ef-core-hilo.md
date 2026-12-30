# 0031. Number outbox rows with EF Core's HiLo generator

- **Status:** Accepted
- **Date:** 2026-12-30
- **Related:** [Messaging](../reference/messaging.md), [ADR 0001](0001-commit-business-changes-and-message-state-together.md), [ADR 0028](0028-build-messaging-on-the-service-bus-sdk.md)

## Context

The relay sends in `SequenceNumber` order, so each number has to come from the module's SQL sequence when the row is added ([ADR 0001](0001-commit-business-changes-and-message-state-together.md)). `Outbox` read the sequence with its own ADO.NET command, which managed the connection, the transaction and the identifier quoting. EF Core's SQL Server provider already does this in its [HiLo value generator](https://learn.microsoft.com/en-us/ef/core/providers/sql-server/value-generation#sequences).

## Decision

Map `SequenceNumber` with `UseHiLo(OutboxMessage.SequenceName)` and add rows with EF's `AddAsync`. The generator runs `SELECT NEXT VALUE FOR` when the row is added, on the context's connection and transaction.

**The sequence keeps its increment of 1.** HiLo reserves a block as large as the increment. A larger one would let each replica hold its own block, and their numbers would no longer follow the order in which rows were added.

This replaces only how ADR 0001 reads the sequence. Its ordering rules are unchanged.

## Alternatives considered

- **Keep the ADO.NET command.** It works, but it's infrastructure code that EF Core already provides.
- **`UseSequence`.** It makes the number a column default, assigned during the insert. EF inserts several rows as a single `MERGE`, whose order SQL Server doesn't guarantee.
- **HiLo with a larger increment.** Fewer round trips, but it breaks the send order.

## Consequences

- Publishing still costs one round trip per event. Within a process the generator fetches numbers one at a time.
- Any code that adds an `OutboxMessage` gets a number, with no separate call to make.
- The schema doesn't change, so existing modules need no migration.

## Evidence

On EF Core 11.0.1, `dotnet ef migrations has-pending-model-changes` reports no changes against the shipped migrations. The Orders integration tests check that several events in one transaction, and rows added alternately by two replicas, are numbered in the order they were added. Changing the increment to 10 fails them, because the model no longer matches its migrations.
