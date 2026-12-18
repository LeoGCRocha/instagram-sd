# ADR 0005: Photo bodies cached cache-aside as a decorator

Status: accepted (2026-12-17)

## Context

A feed page needs the photo bodies for its ids. Reading them from Postgres on every request would dominate the hot path.

## Decision

`CachedFeedPhotoReader` decorates `IFeedPhotoReader`: `photo:{id}` (JSON, TTL 24 h), one `GET` per key in a batch (no `MGET`,
so every command touches one key), Postgres only for the misses. No negative entries. Redis failures degrade to Postgres.
`GetFeed` does not know the cache exists (`AddFeedPhotoCache()` swaps the registration).

## Consequences

- Titles and descriptions are immutable today. Add invalidation before any edit endpoint exists.
- The design notes in the vault do not list `photo:{id}` yet.
