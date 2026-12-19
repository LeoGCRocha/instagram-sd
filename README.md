# Instagram SD

A backend-only Instagram clone built to practice a system design: photo upload straight to S3, a hybrid fan-out feed
(fan-out on write for normal accounts, merge on read for famous ones), and the queues, outbox and caches that hold it
together. Study project: **there is no authentication** (see [ADR 0008](docs/adr/0008-no-authentication.md)).

Design target: 10M users, 1M DAU, peak ~30 uploads/s and ~600 feed reads/s.

## Architecture

![System overview](docs/diagrams/architecture.svg)

Both paths in one line each: **write**, a photo goes client -> S3 -> SQS -> PhotoWorker (conditional update + outbox row in one statement) -> outbox relay -> FeedWorker, which fans out to followers' Redis feeds, or only fills its own window when the account is famous. **Read**, `GET /feed` merges the Redis windows and falls back to a Postgres keyset query whenever the merge cannot be trusted.

| Host | Role |
|---|---|
| `Instagram.Api` | HTTP API: users, follows, photos (upload request, search, download), feed |
| `Instagram.PhotoWorker` | confirms uploads, publishes the outbox, housekeeping job |
| `Instagram.FeedWorker` | fan-out, follow-changed, became-famous backfill, became-normal cleanup |

Libraries: `Domain` (no dependencies) <- `Application` (use cases, ports) <- `Infrastructure` (Postgres/EF/Dapper, Redis, SQS, S3).
Decisions are in [`docs/adr`](docs/adr), flows in [`docs/flows`](docs/flows), working rules in [`AGENTS.md`](AGENTS.md).

## Main flows

| Flow | Diagram |
|---|---|
| Upload to feed: pre-signed PUT, confirm, outbox, fan-out or famous window | [photo-upload](docs/diagrams/photo-upload.svg) |
| Reading the feed: Redis windows, merge check, Postgres fallback | [feed-read](docs/diagrams/feed-read.svg) |
| Follow and the follow-changed handler | [follow](docs/diagrams/follow.svg) |
| Famous lifecycle: 10,000 up, below 9,000 down, backfill and cleanup | [famous-lifecycle](docs/diagrams/famous-lifecycle.svg) |

![From upload to feed](docs/diagrams/photo-upload.svg)

![Reading the feed](docs/diagrams/feed-read.svg)

The HTML sources next to each SVG open in any browser. Step-by-step notes are in [`docs/flows`](docs/flows).

## Run it

Needs .NET 10 SDK and Docker.

```bash
docker compose up -d     # floci (AWS emulator), Postgres, PgBouncer, Redis; the bootstrap job creates bucket and queues
dotnet tool restore
dotnet tool run dotnet-ef database update --project src/Instagram.Infrastructure --startup-project src/Instagram.Infrastructure

DOTNET_ENVIRONMENT=Development dotnet run --project src/Instagram.Api          # http://localhost:5239
DOTNET_ENVIRONMENT=Development dotnet run --project src/Instagram.PhotoWorker
DOTNET_ENVIRONMENT=Development dotnet run --project src/Instagram.FeedWorker
```

floci keeps no state across restarts: re-run `docker compose up -d` (it recreates the bucket and queues) after restarting it.

### Try it

```bash
B=http://localhost:5239
ANA=$(curl -s -X POST $B/users -H 'content-type: application/json' -d '{"name":"Ana","email":"ana@example.com"}' | jq -r .id)
BOB=$(curl -s -X POST $B/users -H 'content-type: application/json' -d '{"name":"Bob","email":"bob@example.com"}' | jq -r .id)
curl -X POST $B/users/$BOB/follow -H "X-User-Id: $ANA"

# Bob uploads: ask for a URL, then PUT the bytes straight to S3 with the same Content-Type
R=$(curl -s -X POST $B/photos -H "X-User-Id: $BOB" -H 'Idempotency-Key: demo-1' -H 'content-type: application/json' \
      -d '{"title":"Sunset","contentType":"image/jpeg","sizeBytes":2048}')
head -c 2048 /dev/urandom > photo.bin
curl -X PUT "$(echo $R | jq -r .uploadUrl)" -H 'Content-Type: image/jpeg' --data-binary @photo.bin

sleep 5
curl -s $B/feed -H "X-User-Id: $ANA"                 # Bob's photo
curl -s "$B/photos?title=sunset"                     # search
curl -s $B/photos/$(echo $R | jq -r .photoId)/download   # signed GET url
```

## API

Identity is the `X-User-Id` header (a missing one is a 401).

| Endpoint | Notes |
|---|---|
| `POST /users` `{name, email}` | 201; 409 for a taken email; 400 for an invalid body |
| `POST /users/{id}/follow`, `POST /users/{id}/unfollow` | 204, idempotent; self-follow is 400, unknown account 404 on follow |
| `POST /photos` `{title, description?, contentType, sizeBytes}` + `Idempotency-Key` | 201 with a pre-signed PUT (10 min); 200 on replay; 422 if the key is reused with another body |
| `GET /photos?title=&cursor=&limit=` | substring search over uploaded photos (3 to 100 characters), newest first, no identity needed |
| `GET /photos/{id}/download` | pre-signed GET for an uploaded photo; 404 otherwise |
| `GET /feed?cursor=&limit=` | newest first, opaque cursor, `limit` 1 to 50 (default 20) |
| `GET /healthz` | liveness |

Every response carries `X-Trace-Id`.

## Tests

```bash
dotnet build && dotnet test    # 0 warnings (warnings are errors); 43 domain + 164 integration tests
```

Integration tests start real Postgres, Redis and floci with Testcontainers (Docker required). `docker-compose.yml` and the
test fixtures pin the same floci version.

## Observability

Logs are JSON, one object per line, with `TraceId` and `SpanId`. One trace id follows a request through the outbox and
SQS into the workers ([ADR 0006](docs/adr/0006-trace-context-through-the-outbox.md)). Set `OTEL_EXPORTER_OTLP_ENDPOINT`
to export traces and metrics to any OpenTelemetry collector. Custom metrics (meter `Instagram`):
`instagram.messages.handled`, `instagram.messages.duration`, `instagram.outbox.published`, `instagram.outbox.lag`,
`instagram.feed.reads` (by `path`: redis, postgres, empty), `instagram.housekeeping.rows`.

## Known limits

Deliberate trade-offs of a study project, none of them hidden:

- The outbox relay has head-of-line blocking: one unpublishable row blocks the ones after it and is retried forever. Delivery is at least once, and an event waits up to the 1 s poll interval before it leaves.
- Lua scripts touch one key each, which suits a single Redis node; a cluster would need batches grouped by hash slot.
- Raw SQL in the repositories and readers is not checked at compile time; the integration tests cover it.
- The empty-feed marker (`feedEmpty`, 30 s) can hide a first photo for that long, except right after a follow.
- A user following 500 famous accounts does not get a newer one until an older one goes.
- Famous windows are fetched per account with `limit + 1` entries, so read volume grows with the famous accounts a user follows.
- Idempotency keys are forgotten after 7 days. Content type is not verified against S3 (the event carries only the size).

## Roadmap

- A small disposable frontend: direct-to-S3 upload with the pre-signed URL, infinite scroll over the cursor, a user picker that sets `X-User-Id` (the bucket CORS already allows `http://localhost:5173` and `:3000`).
- Benchmarks, not yet measured: `GET /feed` at ~600 reads/s for users following 10, 200 and 5,000 accounts (k6), `EXPLAIN (ANALYZE, BUFFERS)` on the feed and search queries at real volume, fan-out time against follower count, and outbox relay throughput across replicas.
