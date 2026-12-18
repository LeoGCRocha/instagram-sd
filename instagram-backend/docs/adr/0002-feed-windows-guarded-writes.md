# ADR 0002: Feed and famous windows: bounded sets with guarded writes

Status: accepted (2026-12-17)

## Context

A user's feed is the newest 50 photos of the accounts they follow. Fan-out on write keeps it in Redis, but a window
that holds one photo looks exactly like a complete window with one photo.

## Decision

`feed:{userId}` and `famousPosts:{accountId}` are sorted sets bounded to the newest 50 (`ZREMRANGEBYRANK`). Every write
goes through one Lua script that does nothing when the key does not exist: **a write never creates a window**.
Windows are created only by a rebuild from Postgres (ADR 0004), so "inactive user" simply means "no feed key" and fan-out
skips them. Writes never touch the TTL; reads refresh it (feed 7 days). A famous window has its own 24 h TTL that reading
does not extend, and is refilled by one caller at a time (`SET NX PX` lock) while the others read Postgres.
`famousFollowing:{userId}` (the famous accounts a user follows) follows the same rules and is capped at 500 accounts.

## Consequences

- A lost Redis degrades to Postgres reads, never to wrong feeds.
- Fan-out only costs the users who opened their feed recently.
- A merged page is trusted only when it holds a full page and reaches no further down than the oldest entry of every full
  window read to its end (`FeedMerge.IsComplete`); otherwise the page comes from Postgres.
