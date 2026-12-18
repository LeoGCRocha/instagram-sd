# Instagram SD

Backend-first Instagram clone that implements a system design for practice and portfolio. The design is the spec; the code is the proof that it holds at scale. The owner is a backend engineer: treat the critical paths below as their practice ground.

## Sources of truth

- Design (wins on conflict): `~/dev/vault/dev-vault/System Design Walkthrough/Instagram/` — `Mermaid Diagrams.md` (flows), `SD - Whiteboard.md` (requirements, entities, endpoints, capacity).
- Architecture-as-code: the `.sd` DSL model of this system, made with SystemCanvas (`~/dev/sdflow`). It is a capacity view, not the flow spec.
- When the code needs to deviate from the design, update the vault note or ask the owner first.

## Working split

**Owner implements** (agent scaffolds the interface and tests, explains, reviews; writes the implementation only when asked):
1. Upload: `POST /photos` with pre-signed PUT, idempotency key, `PhotoWorker`.
2. `FeedAggregatorWorker`: hybrid fan-out.
3. `GET /feed`: Redis read path, merge, cursor and keyset fallback.

**Agent drives**: local infra (compose, bucket and queue bootstrap), solution scaffolding, migrations, follow/unfollow CRUD, observability, integration tests, minimal frontend, docs.

The frontend exists to validate behaviour: direct-to-S3 upload with pre-signed URL, infinite scroll over the cursor. Keep it small and disposable.

## Stack and layout

.NET 10, one solution, three hosts sharing three libraries:

- Hosts: `Api`, `PhotoWorker`, `FeedWorker`.
- Libraries: `Domain` (no dependencies), `Application` (use cases, ports), `Infrastructure` (Npgsql/EF, Redis, SQS, S3 adapters).
- Dependencies point inward. Hosts compose; they hold no business logic.
- Data: Postgres (behind PgBouncer), Redis, S3, SQS.

## Quality bar: production, at scale

Design for 10M users, 1M DAU, peak ~30 uploads/s and ~600 feed reads/s, ~2 TB/day of photos, 5-year retention. Write code as if it ships.

- Performance is a requirement. State the expected complexity and round trips of each hot path (feed read, fan-out write) and measure it before calling it done.
- Make every consumer idempotent and every write safe to replay; queues are at-least-once.
- Use async I/O end to end, pass `CancellationToken`, keep queries bounded (keyset pagination, indexed, `LIMIT`).
- Batch and pipeline Redis calls; fan-out loops send pipelined commands.
- Give every queue a DLQ and every external call a timeout and retry policy.
- Emit structured logs, metrics, and traces with correlation ids across API, SQS, and workers (done: ADR 0006).
- Keep nullable reference types on, warnings as errors, analyzers on.
- Write integration tests against real Postgres, Redis, and the AWS emulator (Testcontainers). Unit-test Domain and Application logic.
- Prefer small, deep modules with narrow interfaces over layers that only forward calls.

## Domain decisions (from the design)

- Ids are uuidv7. `Photo.status`: `pending | uploaded | error`, updated with a conditional update. `UserFollow` is unique on `(followerId, followingId)`.
- Famous account: 10,000 followers or more (back to normal below 9,000). Famous accounts skip fan-out; normal accounts fan out on write.
- Redis keys: `feed:{userId}` (ZSET, newest 50, trimmed with `ZREMRANGEBYRANK`), `famousFollowing:{userId}` (SET), `famousPosts:{accountId}` (TTL 24h, single-flight refill), famous flag cache with TTL. Skip fan-out writes to inactive users; they read from Postgres.
- Feed read: merge precomputed ids with famous posts, sort by id, return a cursor. Deep scroll uses keyset `(createdAt, id) < cursor` on Postgres.
- Event name is `PhotoUploaded` (the Mermaid high-level diagram says `PhotoReady`; the sequence diagrams win).
- `PhotoUploaded` is JSON `{photoId, ownerId, createdAt}` (`Application/Photos/PhotoUploaded`, serialized with `PhotoUploadedJsonContext`) on the feed-aggregator queue. It goes through a transactional outbox: `PhotoRepository.TryMarkUploadedAsync` confirms the photo and inserts an `outbox_messages` row in one transaction, and `OutboxRelay` (hosted in `PhotoWorker`) publishes pending rows by message type. Only the confirming call records the event, so replays and races add none. Relay delivery is at least once, so consumers stay idempotent. `PhotoWorker` only publishes: the famous-versus-normal decision belongs to the `FeedAggregatorWorker`.
- The famous flag (`famousFlag:{id}`) has a 1-day TTL as a safety net. The planned primary mechanism is event-driven: follow and unfollow write a trigger event through the same outbox, and a consumer recomputes the flag from Postgres (bounded count). Events are recompute triggers, never deltas, because standard queues deliver duplicates and out of order.

## AWS emulation

Default: **floci** (MIT, no account) on `localhost:4566`. Make the endpoint configuration-only so LocalStack (needs `LOCALSTACK_AUTH_TOKEN` in an untracked `.env`) or real AWS works without code changes. Run Postgres, PgBouncer, and Redis as plain containers.

- Create the queue before wiring bucket notifications. The emulator sends an `s3:TestEvent` without `Records`; `PhotoWorker` ignores it.
- Pre-signed URLs embed the SDK client's endpoint. Build them with a client whose endpoint the browser can reach (`localhost`), and set `ForcePathStyle`. Set `Protocol = Protocol.HTTP` on `GetPreSignedUrlRequest` locally; the SDK presigns `https` by default.
- Set `FLOCI_AUTH_VALIDATE_SIGNATURES=true` (off by default) so forged or tampered pre-signed URLs fail with 403.
- Enforce upload size and content type in `PhotoWorker` after the event, and verify them on real AWS; emulators do not prove those limits.
- S3 event keys arrive URL-encoded; decode before use.

## Persistence

- EF Core 10 (Npgsql provider) with snake_case naming; entity configs live in `Infrastructure/Persistence/Configurations`. Keep package versions on the 10.x line (11.x targets net11).
- Migrations: `dotnet tool run dotnet-ef migrations add <Name> --project src/Instagram.Infrastructure --startup-project src/Instagram.Infrastructure --output-dir Persistence/Migrations`. They connect straight to Postgres (`localhost:5432`, override with `INSTAGRAM_MIGRATIONS_CONNECTION`), never through PgBouncer.
- The app connects through PgBouncer (`localhost:6432`, transaction pooling): set `No Reset On Close=true` on the connection string. PgBouncer 1.24+ tracks protocol-level prepared statements, so `Max Auto Prepare` is allowed once a benchmark shows a gain.
- Keep session state out of the app connection: no session-level `SET`, advisory locks, or `LISTEN`.
- One `NpgsqlDataSource` is shared by EF and by Dapper; the hot keyset feed query uses Dapper, everything else EF.
- Write status changes with a conditional `ExecuteUpdateAsync` (`WHERE status = 'Pending'`), never load-modify-save.

## Redis

- Redis stays plain (local container `localhost:6379`; ElastiCache-compatible in AWS). Register with `AddRedis(connectionString)`: one shared `IConnectionMultiplexer` with `AbortOnConnectFail=false`; take `GetDatabase()` per use.
- Build every key through `RedisKeys` (`Infrastructure/Caching`). Stay clear of commands managed services restrict (for example `CONFIG`).
- Redis holds derived, rebuildable data (feeds, famous caches); Postgres is the source of truth.
- Feeds and famous windows are bounded "newest N" sorted sets (`IFeedWindows`): member = photo id, score = `FeedOrdering.ScoreOf(createdAt)` (microseconds since the epoch, one-to-one with the Postgres keyset `(created_at, id)`). Writes are guarded by one Lua script: if the key does not exist nothing is written. A write must never create a window, because a one-photo window looks complete. Windows are created only by a rebuild from Postgres, and "inactive user" means "no feed key". Writes never touch the TTL; reads refresh it. Keep write batches to about a thousand keys.
- Script calls use `ScriptEvaluateRespAsync` (the recommended API; the script is cached and re-sent only on a NOSCRIPT retry) inside an `IBatch`, and the caller disposes the leased results. The script replies nil when it skips, so `IsNull` means "window absent".
- Tests use `Testcontainers.Redis` (`RedisFixture`), not mocks. Keep every Testcontainers module on one version: `Floci.Testcontainers.Aws` 1.1.0 needs core 4.16.0, and a 4.17.0 module breaks it with `MissingMethodException`.

## Running locally

- `docker compose up -d` starts floci, Postgres, PgBouncer, and Redis, and the `aws-bootstrap` job recreates the bucket and queues (floci keeps no state across restarts).
- Apply migrations once: `dotnet tool run dotnet-ef database update --project src/Instagram.Infrastructure --startup-project src/Instagram.Infrastructure` (direct to Postgres on 5432). No host migrates by itself.
- `DOTNET_ENVIRONMENT=Development dotnet run --project src/Instagram.Api` serves HTTP on `http://localhost:5239`; its settings add `ConnectionStrings:Redis`, `Aws:PublicServiceUrl` (the endpoint the client can reach, it ends up inside pre-signed URLs) and `S3:Bucket`.
- `DOTNET_ENVIRONMENT=Development dotnet run --project src/Instagram.PhotoWorker` runs the worker: it confirms uploads, relays the outbox and runs the housekeeping job. Its settings (`ConnectionStrings:Postgres` through PgBouncer, `Aws:ServiceUrl`, the `Sqs:*QueueUrl` entries) live in `appsettings.Development.json`. Without `Aws:ServiceUrl` the SQS client uses the default AWS credentials chain.
- `DOTNET_ENVIRONMENT=Development dotnet run --project src/Instagram.FeedWorker` runs the feed consumers: fan-out (`PhotoUploaded`), `follow-changed`, `became-famous` and `became-normal`. Famous accounts write only their own window; normal accounts fan out to followers whose feed exists in Redis. Settings add `ConnectionStrings:Redis` (`localhost:6379`).
- Stop a background worker by PID (`pgrep -f "[I]nstagram.FeedWorker"`). A pattern without the bracket trick also matches the shell running `pkill`.
- Telemetry: every host calls `AddInstagramTelemetry`. Logs are JSON with trace ids; traces and metrics go to OTLP only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set. The trace context rides in `outbox_messages.trace_parent` and the SQS attribute `traceparent` (ADR 0006).
- Pin image versions: `docker-compose.yml` and `tests/**/FlociFixture.cs` use the same floci tag. AWS SDK v4 leaves collection properties (for example `MessageAttributes`) null until assigned.

## Working agreements

- Before using a library API, check current docs (Context7).
- Interfaces are for ports and boundaries (`IPhotoRepository`, `IFeedWindows`, `IUploadUrlSigner`): anything with I/O, a second implementation or a decorator. Use cases are concrete sealed classes that hosts inject directly (`ConfirmPhotoUpload`, `GetFeed`); add an interface only when something needs to substitute one. Handlers never take `IServiceScopeFactory` or call `GetRequiredService`; background workers get singleton-safe services, with data access through `IDbContextFactory`.
- Cover each owner-implemented path with a failing test first when asked to scaffold it.
- Record non-obvious decisions as short ADRs in `docs/adr/`.
- Report outcomes with evidence: command output for builds, tests, and benchmarks.
