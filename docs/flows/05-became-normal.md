# 05. An account goes back to normal

Mirror of 04, with hysteresis: famous from 10,000 followers, back to normal only below 9,000. The band between them keeps an
account near the threshold from flipping on every follow and triggering a full backfill each time.

![Famous lifecycle](../diagrams/famous-lifecycle.svg)

```mermaid
flowchart TD
    U["Unfollow event {A, B}<br/>(only unfollow lowers the count)"] --> V
    V["UPDATE users SET is_famous = false<br/>+ INSERT outbox 'BecameNormal' {B}<br/>WHERE id = B AND is_famous AND follower_count < 9000<br/>(ONE statement, after TryMarkFamousAsync returned false)"]
    V -->|1 row| Q[SQS became-normal] --> W
    V -->|0 rows| N[nothing: the common case]
    W["Consumer: message {B}<br/>SET famousFlag:B 0 BEFORE reading"] --> R{"Is B famous again<br/>in Postgres?"}
    R -->|yes| X["write nothing"]
    R -->|no| P["loop: one page of B's followers (1000, keyset)"]
    P --> S["SREM famousFollowing:{follower} B<br/>DEL feed:{follower}<br/>(two pipelines of 1000 commands)"]
    S --> C{"full page?"}
    C -->|yes| P
    C -->|no| F["end"]
```

## Decisions

- **Feeds: delete and rebuild.** After the flip, B's recent posts lived only in `famousPosts:B`, so no `feed:{follower}` has
  them. Merging would cost one write per follower, inactive ones included. Deleting costs one `DEL` per follower, and only
  the ones who come back pay for a rebuild (single-flight, from Postgres). Hysteresis keeps the flip rare. Leaving the gap was rejected.
- **`famousFollowing` stays "built".** `SREM` only removes B; the sentinel `_` stays, so the set does not rebuild for nothing.
- **Race between flip and flip back.** The consumer checks `users.is_famous` in Postgres (not the cache) before starting; if B is
  famous again it writes nothing. The check is not atomic with the writes, so a page can slip through; the 7-day TTL and the
  per-user rebuild repair it. The backfill (04) does not make the mirror check.
- **No chain.** The flip back only happens below 9,000 followers, so one message walks every page (about 9 pipelined Redis
  round trips). No cursor in the message and no fork; a redelivery only repeats idempotent writes.
- **Flag before the first page**, for the same reason as 04: a follow handled from then on already takes the normal branch.
