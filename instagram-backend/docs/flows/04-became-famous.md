# 04. An account becomes famous

Triggered by the `became-famous {B}` outbox row written together with the `UPDATE` (see 03). If the worker dies before the
commit nothing changed and the redelivery redoes it; after the commit the event is certain to go out.

![Famous lifecycle](../diagrams/famous-lifecycle.svg)

```mermaid
flowchart TD
    O["outbox: became-famous {B}"] --> Q[SQS] --> W
    W["Consumer: message {B, cursor}<br/>first page: SET famousFlag:B 1 EX 1 day BEFORE reading"] --> P["One page of B's followers<br/>(1000, keyset on follower_id > cursor)"]
    P --> S["GUARDED SADD famousFollowing:{follower} B<br/>(only if the set exists; pipeline of 1000 commands)"]
    S --> C{"full page?"}
    C -->|yes| N["publish {B, cursor: last id}"]
    C -->|no| F["end of chain"]
```

Each message handles one page and finishes well inside the 60 s visibility timeout. `SADD` is idempotent, so reprocessing a page is harmless.

## Decisions

- **Flag first, not last.** With the flag set at the end, a follow whose event arrives after the follower's page (already passed)
  and before the end of the chain would be handled as a normal follow, and the follower would never get B. With the flag
  set before the first page, a follow committed earlier sits on a page the chain still has to read; a follow committed
  later is handled with the flag already on and does its own `SADD`.
- **Guarded `SADD`.** Writing to a set that does not exist would create a one-account set that looks complete. A user
  without a set rebuilds it from Postgres on the next feed read, so the backfill only writes to sets that are already built.
- **"Built" marker.** The set carries the sentinel member `_`. Without it the reader rebuilds: short lock (single-flight),
  sentinel first (creates the key), Postgres query (famous accounts the user follows, limit 500), `SADD`. A user with no famous
  follows holds only the sentinel, so it does not rebuild on every read.
- **7-day TTL**, renewed on read and never on write: an inactive user expires and any drift heals itself.
- **Forked chain: accepted.** If a worker publishes the next page and dies before deleting the current message, every later
  page runs twice. The result is correct and the cost doubles.
- **Photo during the backfill: accepted.** A follower the chain has not reached yet sees B's new photos only once it does.
- **`famousPosts:B` is not filled here.** A cold window is read from Postgres until the single-flight refill fills it
  (`IFamousFeedRefil`). `famousFlag:B` is set as described above.
