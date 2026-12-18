# ADR 0007: Housekeeping: abandoned uploads and idempotency keys

Status: accepted (2026-12-17)

## Context

A client can ask for an upload URL and never upload, leaving a `Pending` photo forever. `photo_upload_requests` grows
without bound.

## Decision

`PhotoHousekeepingJob` (in `PhotoWorker`, every 5 minutes) runs `RunPhotoHousekeeping`: Pending photos older than 1 hour
become `Error` with reason `upload expired` (well past the 10 minute URL lifetime), and idempotency rows older than 7 days
are deleted. Both are batched (500) with `FOR UPDATE SKIP LOCKED` and conditional, so replicas and replays are harmless. The
Pending sweep is served by the partial index `ix_photos_created_at_pending`.

## Consequences

- A retry that reuses an idempotency key after 7 days creates a new photo.
- Metric `instagram.housekeeping.rows` shows how much is abandoned.
