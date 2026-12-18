# TODO

Last updated: 2026-12-17. Read `AGENTS.md` first (rules, design decisions, how to run things) and `README.md` (what exists).

## Where we are

The backend is feature complete for the study scope, and it was run by hand end to end on the compose stack
(users -> follow -> `POST /photos` -> PUT to S3 -> PhotoWorker -> outbox -> FeedWorker -> `GET /feed`, plus search and
download; the downloaded bytes matched the uploaded ones).

Last test run (2026-12-17): 43 domain tests and 164 integration tests, all passing, build with 0 warnings
(warnings are errors).

Done in this pass:
- The 4 failing AWS tests: floci pinned to 2.5.0 (2.6.0 answers 301 for path-style calls from the .NET SDK), and the
  expiry assertion accepts 600 or 601 (the SDK rounds the lifetime up to whole seconds).
- Image versions pinned in `docker-compose.yml` (floci, aws-cli, pgbouncer).
- `FamousPolicy.IsFamous` is `>= 10,000`, same as the SQL, the tests and flow 03.
- `POST /users`, `GET /photos?title=` (trigram index, keyset), `GET /photos/{id}/download` (pre-signed GET).
- Feed: a merged page is only trusted when it cannot hide older photos (`FeedMerge.IsComplete`). This was a real bug:
  with a full personal window and a famous window holding older entries, a deep page skipped the photos in between
  (regression test `A_full_personal_window_cannot_be_skipped_by_famous_entries_older_than_it`).
- `famousFollowing` is capped at 500 accounts on write (Lua guard); following a famous account clears `feedEmpty`.
- Housekeeping job: abandoned `Pending` uploads expire after 1 hour, idempotency rows after 7 days (partial index
  `ix_photos_created_at_pending`); DLQ retention is 14 days against 4 for the source queue.
- Observability: JSON logs with trace ids, OpenTelemetry traces and metrics, trace context carried through the outbox
  and SQS, `X-Trace-Id` response header.
- The API had no `ConnectionStrings:Redis` in `appsettings.Development.json` and could not start; fixed.
- 8 ADRs in `docs/adr`, a README, and `AGENTS.md` brought up to date.
- Cleanup: interfaces only for ports and boundaries (use cases are concrete classes now); endpoint filters for identity
  (`RequireUserFilter`) and domain validation (`DomainValidationFilter`) instead of per-endpoint code; `GetFeed` split into
  named steps; `AddSqsConsumer<T>` for the consumers; the Redis Lua scripts live in `Caching/Scripts/*.lua`.

## What is left

### 1. GitHub repository
- Create the repository and push. Nothing in this pass was committed. Check `git status` first: `.env` files are ignored,
  `.env.example` is not.

### 2. Minimal frontend (disposable)
- Direct-to-S3 upload with the pre-signed URL (repeat the signed `Content-Type`), infinite scroll over the cursor,
  a user picker that sets `X-User-Id`. The bucket CORS already allows `http://localhost:5173` and `:3000`.

### 3. Benchmarks (nothing here is measured yet)
- `GET /feed` against ~600 reads/s with users following 10, 200 and 5,000 accounts (k6 `constant-arrival-rate`, p95 and
  error-rate thresholds), after seeding a realistic follow graph. Run `EXPLAIN (ANALYZE, BUFFERS)` on `FirstPageSql`,
  `NextPageSql` and the search queries with real volume; the plans checked so far were on small tables.
- Fan-out time vs follower count (1K, 10K) against the 60 s visibility timeout; a pipelined batch of 1000 guarded writes.
- Outbox relay throughput and `SKIP LOCKED` with several replicas through PgBouncer; `Pollers` x `MaxMessages` vs the
  PgBouncer pool (default 20).
- Famous fetch volume: every famous account contributes up to `limit + 1` entries (~1.4 KB each, ~140 KB per read at 100
  accounts). Idea: use the personal page's `limit`-th score as a lower bound for the famous reads. Not done on purpose:
  it changes the "window read to its end" logic of `FeedMerge.IsComplete`, so measure first.
- Read replica for the deep keyset query only (never for the rebuild).

### 4. Smaller leftovers
- Update the vault: `photo:{id}` (cached bodies, decorator), the rebuild and empty-marker rules, `famousPosts` as a
  write-maintained sorted set (not `DEL` + 24 h TTL), the feed score in microseconds, the `worker1 ~> sqs2` edge at 100%.
- Content type validation needs an S3 `HeadObject` (the event only carries size). Decide if one call per photo is worth it.
- Local database holds rows from manual runs (users `E2E*`, `ana*@e2e.test`, a few photos, outbox rows).

## Decisions already made
- .NET 10, one solution: hosts `Api`, `PhotoWorker`, `FeedWorker` over `Domain` / `Application` / `Infrastructure`.
- floci is the default emulator (config-only endpoint; LocalStack Hobby is plan B). Redis and Postgres stay plain containers.
- EF Core for writes; Dapper for the hot feed read and the search. Conditional `ExecuteUpdate`/SQL, never load-modify-save.
- Depend on interfaces; handlers never take `IServiceScopeFactory`. Workers use singleton services over `IDbContextFactory`.
- Business rules live in the domain (`Photo.EvaluateUpload`); use cases only load, persist the verdict and publish via outbox.
- Standard SQS queues: at least once, unordered. Every consumer is idempotent; every queue has a DLQ.
- Redis: guarded Lua writes (never create a window), bounded newest-50 windows, "inactive" = no feed key.
- Redis stays plain but ElastiCache compatible (no `CONFIG`, endpoint via config).
- Famous: 10,000 followers or more up, below 9,000 back down (hysteresis); `famousFlag:{id}` TTL 1 day as a safety net.
- No authentication: identity is the `X-User-Id` header (ADR 0008).

## Known limits (deliberate, for now)
- The outbox relay has head-of-line blocking: one unpublishable row blocks the ones after it and is retried forever.
  Fix when needed with an attempts counter and a failed state. Delivery is at least once.
- The relay adds up to its poll interval (1 s) of latency before an event leaves.
- Lua scripts hit one key each; a clustered Redis would need batches grouped by hash slot (single node is fine).
- `RespResult` (newer StackExchange.Redis API) returns leased buffers; callers dispose them.
- Raw SQL in the repositories and readers is not compile-time checked; tests cover it.
- The empty-feed marker (`feedEmpty`, 30 s) can hide a first photo for that long, except after a follow.
- When a user already follows 500 famous accounts, a newer one is not added to `famousFollowing` until an older one goes.
- Famous windows are fetched per account with `limit + 1` entries (volume grows with the famous accounts a user follows).
- Idempotency keys are forgotten after 7 days.

## Resume checklist
```bash
cd instagram-backend
docker compose up -d                 # floci, postgres, pgbouncer, redis, aws-bootstrap (recreates bucket and queues)
dotnet tool restore && dotnet tool run dotnet-ef database update --project src/Instagram.Infrastructure --startup-project src/Instagram.Infrastructure
dotnet build && dotnet test          # expect 0 warnings; 43 + 164 tests passing
DOTNET_ENVIRONMENT=Development dotnet run --project src/Instagram.Api          # :5239
DOTNET_ENVIRONMENT=Development dotnet run --project src/Instagram.PhotoWorker
DOTNET_ENVIRONMENT=Development dotnet run --project src/Instagram.FeedWorker
```
Migrations: `dotnet tool run dotnet-ef migrations add <Name> --project src/Instagram.Infrastructure --startup-project src/Instagram.Infrastructure --output-dir Persistence/Migrations`
(direct to Postgres on 5432, never through PgBouncer). Stop background workers by PID with `pgrep -f "[I]nstagram.FeedWorker"`.
