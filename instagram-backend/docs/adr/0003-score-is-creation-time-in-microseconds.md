# ADR 0003: Feed score = creation time in microseconds

Status: accepted (2026-12-17)

## Context

The Redis windows and the Postgres keyset fallback must order photos identically, or a cursor from one source is
meaningless to the other.

## Decision

The sort score is the photo's `created_at` in microseconds since the Unix epoch (`FeedOrdering.ScoreOf`). Postgres stores
microseconds and `Photo.CreatedAt` is truncated to them, so a score maps one to one onto `(created_at, id)`. The cursor is
the opaque base64url of `(score, photoId)`, strictly `<` the last item shown.

## Consequences

- One cursor works on Redis windows and on the database keyset.
- Redis stores scores as doubles, exact for integers up to 2^53: microsecond timestamps stay below that until about 2255.
- Ties on the same microsecond break by photo id (uuidv7).
