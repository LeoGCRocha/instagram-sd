# ADR 0004: Feed rebuild: sentinel first, single flight, empty marker

Status: accepted (2026-12-17)

## Context

A feed with no Redis window is rebuilt from Postgres on the first read. Concurrent fan-out writes must not be lost
between the read and the write, and a ZSET cannot be empty.

## Decision

Short single-flight lock (`SET NX PX`, never released, it expires), then create the key with a sentinel member FIRST, then
read the newest 50 from Postgres (the PRIMARY, never a replica), then `ZADD` (idempotent), then drop the sentinel. A photo
committed before the read is in the query; one committed after it fires an event whose guarded write finds the key already
there. A window still carrying the sentinel is reported as missing, so readers go to Postgres. On failure the key is deleted.
Only the top of the feed (no cursor) builds a window. An empty result leaves no key and writes `feedEmpty:{userId}` for 30 s.

## Consequences

- A user who was empty a moment ago can wait up to 30 s to see a first photo, except that following an account clears the marker.
- A deep scroll with no window reads Postgres directly and creates nothing.
