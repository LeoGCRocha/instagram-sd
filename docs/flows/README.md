# Flows: follow, unfollow and famous accounts

One file per flow. The diagrams live in [`../diagrams`](../diagrams) (HTML source plus the SVG used here).

| File | Flow |
|---|---|
| [01-follow.md](01-follow.md) | `POST /users/{id}/follow` |
| [02-unfollow.md](02-unfollow.md) | `POST /users/{id}/unfollow` |
| [03-follow-changed-handler.md](03-follow-changed-handler.md) | consumer of the follow event (A's side and B's side) |
| [04-became-famous.md](04-became-famous.md) | an account turns famous (paged backfill) |
| [05-became-normal.md](05-became-normal.md) | an account goes back to normal |
| [06-photo-published.md](06-photo-published.md) | a confirmed photo: fan-out or famous window |

## Principles

- **One SQL statement** makes the change, the `follower_count` update and the outbox row. `ON CONFLICT DO NOTHING`: repeating it changes nothing.
- **The event notifies, the consumer recomputes.** The event carries ids only (`follower`, `following`, `kind`), never the count.
- **Level-triggered handler.** It decides from the current `follower_count`, so duplicates and out-of-order delivery reach the same result.
  No `SET NX EX`, no idempotency table.
- **The flip is detected by a conditional `UPDATE`** (`WHERE is_famous = false`): only one worker gets a row back.
  The same statement writes the flip event to the outbox (the `TryMarkUploadedAsync` pattern).
- **Source of truth: `users.is_famous`** in Postgres. `famousFlag:{id}` in Redis is a cache (1-day TTL as a safety net).
- **Redis effects always happen after the commit**, done by a consumer, never by the API.

## Redis keys

| Key | Type | Role |
|---|---|---|
| `feed:{userId}` | ZSET | personal feed, up to 50 items, 7-day TTL renewed on read |
| `feedEmpty:{userId}` | string | empty-feed marker, 30 s |
| `famousFollowing:{userId}` | SET | famous accounts the user follows (sentinel member `_` marks it as built) |
| `famousPosts:{accountId}` | ZSET | a famous account's post window, 24 h TTL |
| `famousFlag:{accountId}` | string | cache of `users.is_famous`, 1-day TTL |

## Accepted limits

- Unfollowing a normal account: one of B's photos can reappear once if a fan-out is in flight.
- `UPDATE follower_count` on a celebrity serializes on one row. A sharded counter is the way out if it ever shows up in measurements.
