# ADR 0001: Transactional outbox for every event

Status: accepted (2026-12-17)

## Context

Photo confirmation, follow and unfollow, and the famous flips all have to publish an event to SQS. Writing to Postgres and
then calling SQS can lose the event (crash in between) or publish an event for a change that rolled back.

## Decision

The change and its event are written by ONE SQL statement: the conditional update (or insert) and
`INSERT INTO outbox_messages ... SELECT ... FROM <the CTE that changed something>`. A replay or a race loser changes
nothing, so it records no event. `OutboxRelay` (hosted in `PhotoWorker`) claims rows with `FOR UPDATE SKIP LOCKED`,
sends them to the queue for their type and marks them processed. Processed rows are deleted after 7 days.

## Consequences

- Delivery is at least once: a crash between send and commit republishes the row. Every consumer is idempotent.
- The relay adds up to its poll interval (1 s) of latency, and several replicas can run it safely.
- Known limit: one row that can never be published blocks the rows after it and is retried forever. Fix when needed with
  an attempts counter and a failed state.
- Events are recompute triggers, never deltas: standard queues deliver duplicates and out of order.
