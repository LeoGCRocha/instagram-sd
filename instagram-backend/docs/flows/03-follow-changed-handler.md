# 03. `follow-changed` consumer

Receives `{follower: A, following: B, kind}` in the `FeedWorker`. It does two independent, idempotent things:
A's side (the follower's feed) and B's side (did B become famous?).

![Follow and its follow-changed handler](../diagrams/follow.svg)

```mermaid
flowchart TD
    E["Event {A, B, kind}<br/>may be duplicated and out of order"] --> F{"Is B famous?<br/>famousFlag:B, miss -> users.is_famous"}

    F -->|yes, follow| S1["SADD famousFollowing:A B"]
    F -->|yes, unfollow| S2["SREM famousFollowing:A B"]
    F -->|no, follow| M["Merge: B's latest 50 photos (Postgres)<br/>guarded ZADD into feed:A (only if the key exists)<br/>trim to 50<br/>DEL feedEmpty:A"]
    F -->|no, unfollow| D["DEL feed:A<br/>(rebuild on next read)"]

    S1 & S2 & M & D --> V
    V["UPDATE users SET is_famous = true<br/>+ INSERT outbox 'became-famous' {B}<br/>WHERE id = B AND NOT is_famous AND follower_count >= 10000<br/>(ONE statement)"]
    V -->|1 row| BF["-> 04-became-famous.md"]
    V -->|0 rows| V2["UPDATE back to normal (< 9000)<br/>-> 05-became-normal.md"]
    V2 -->|0 rows| N[nothing: the common case]
```

## Why it is safe

- Every step depends on the current state (Postgres), not on the event beyond its ids.
- Repeated `SADD`, `SREM`, guarded `ZADD` and `DEL` give the same result.
- A missing `feed:A` during the merge: nothing happens, and the rebuild on the next read already sees the follow (the handler runs after the commit).

## Race: A follows B while B turns famous

A's side may read "normal" and merge; the backfill ([04](04-became-famous.md)) then includes A anyway, because A is already
in `user_follows`. Both orders end with B in A's `famousFollowing`.
