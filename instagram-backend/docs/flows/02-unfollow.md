# 02. Unfollow: `POST /users/{id}/unfollow`

Mirror of follow.

```mermaid
sequenceDiagram
    actor A as User A
    participant API
    participant PG as Postgres
    participant R as OutboxRelay
    participant Q as SQS (follow-changed)
    A->>API: POST /users/B/unfollow
    API->>PG: ONE statement:<br/>DELETE user_follows ... RETURNING<br/>UPDATE users SET follower_count - 1 (only if deleted)<br/>INSERT outbox {follower: A, following: B, kind: unfollow} (only if deleted)
    PG-->>API: deleted? (yes / was not following)
    API-->>A: 204 (both cases)
    R->>Q: publish
```

## Rules

- Not following, or B does not exist: nothing is written, 204 (an extra lookup is not worth it).
- Self-unfollow: 400 (same domain rule as follow).
- The API does **not** run `DEL feed:{A}`: if it crashed between the commit and the `DEL`, the feed would stay wrong for 7 days.
  The consumer does it after the commit (see 03).
