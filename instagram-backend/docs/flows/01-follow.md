# 01. Follow: `POST /users/{id}/follow`

A follows B. The API only writes; no Redis effect happens here.

```mermaid
sequenceDiagram
    actor A as User A
    participant API
    participant PG as Postgres
    participant R as OutboxRelay
    participant Q as SQS (follow-changed)
    A->>API: POST /users/B/follow (X-User-Id: A)
    API->>PG: ONE statement:<br/>INSERT user_follows ON CONFLICT DO NOTHING<br/>UPDATE users SET follower_count + 1 (only if inserted)<br/>INSERT outbox {follower: A, following: B, kind: follow} (only if inserted)
    PG-->>API: inserted? (yes / already followed)
    API-->>A: 204 (both cases)
    R->>PG: read outbox (SKIP LOCKED)
    R->>Q: publish (at least once)
```

## Rules

- Self-follow: rejected (an existing constraint). Unknown B: FK violation `23503` -> 404.
- Already following: nothing is written, neither the counter nor the outbox. Same response (idempotent).
- The consumer is in [03-follow-changed-handler.md](03-follow-changed-handler.md).

## Tests

- A repeated follow does not increment `follower_count` twice and writes a single outbox row.
- Concurrent follows of B by different users: the final count is exact.
