# TODO

Last updated: 2026-12-08. Read `AGENTS.md` first: it holds the rules, the design decisions and how to run things.

## Where we are

The slice from "S3 object created" to "photo in a follower's Redis feed" works end to end and is tested.
It was also run for real on the compose stack (both workers, floci, PgBouncer, Redis).

```text
S3 upload ─▶ photo-uploaded queue ─▶ PhotoWorker: ConfirmPhotoUpload
                                       (conditional update + outbox row, ONE SQL statement)
                                          │
                                          ▼  OutboxRelay (hosted in PhotoWorker)
                                   feed-aggregator queue ─▶ FeedWorker: FanOutToFollowers
                                                              (follower pages ─▶ guarded Redis writes)
```

Last test run: 26 domain tests and 66 integration tests, all passing. Build has 0 warnings (warnings are errors).

**What does NOT exist yet:** the exit of the system. `POST /photos` exists; users and follows are still seeded with SQL,
and nothing reads a feed. Feeds are only created by a rebuild (step 2 below), so in real use the
fan-out currently finds no feed to write to.

## Next steps (in order)

### 1. `POST /photos` — DONE (2026-12-08)
- Idempotent insert in ONE statement: `photo_upload_requests` first (`ON CONFLICT DO NOTHING`), the photo only
  `FROM req`, so a loser writes nothing; a second query fetches the winner. Unknown owner = FK violation `23503`.
- Same key + different body -> 422; 201 on create, 200 on replay (URL re-signed every time, never stored).
- `S3UploadUrlSigner`: SigV4 PUT, Content-Type signed, 10 min TTL, endpoint from `Aws:PublicServiceUrl`.
- Identity is a temporary `X-User-Id` header (`PhotoEndpoints.CurrentUser`), replace when auth exists.
- Not yet run by hand on the compose stack (curl POST -> PUT -> photo `Uploaded`).

### 2. Step 3c: feed rebuild and `GET /feed` (owner implements; agent scaffolds tests)
**Scaffold done (2026-12-11).** Endpoint, DI, ports and DTOs exist; the core is `NotImplementedException` with `TODO(owner)`:
`Domain/FeedMerge.Page`, `Application/Feeds/GetFeed`, `Infrastructure/Caching/Redis{FeedWindowReader,FamousFollowingReader,FeedRebuilder}`,
`Infrastructure/Persistence/FeedPhotoReader` (Dapper). Red tests: `FeedMergeTests`, `GetFeedTests`, `FeedRebuilderTests`,
`GetFeedEndpointTests.A_valid_request...`. `FeedCursor` (opaque base64url of score:id) is implemented and tested.

- **Rebuild protocol** (closes a race, order matters): take a short single-flight lock (`SET NX PX`) ->
  create the key with a sentinel member FIRST -> read the newest 50 from Postgres -> `ZADD` them (idempotent) ->
  drop the sentinel. A photo committed before the DB read is in the query; one committed after it fires an event whose
  guarded write finds the key already there.
- **The rebuild must read the PRIMARY**, never a replica: the argument above needs it to see every earlier commit.
- Feed key TTL: 7 days, refreshed on read, never on write (so writes cannot keep an inactive user's feed alive).
- Cursor: `(score, member)` in Redis maps one to one onto `(created_at, id)` in Postgres. When the window is exhausted
  (page asks for items older than the oldest kept and the window is full), fall back to the Postgres keyset query.
- Famous accounts are merged at read time later (step 4). Keep the merge a separate, testable function.
- Mind the empty case: a sorted set cannot be empty, so "user has no posts" looks like a miss. Needs a short-lived
  negative marker so it does not hit Postgres on every read.
- Hot read query is the one place meant for Dapper (shared `NpgsqlDataSource`); everything else stays EF.
- Tests to write first: concurrent rebuild takes the lock once; photo confirmed during a rebuild is not lost
  (the race test); TTL refreshed on read and not on write; cursor pagination across the Redis/Postgres boundary.

### 3. Follow and unfollow API, minimal user creation (agent)
- Plain CRUD over `user_follows` (unique `(follower_id, following_id)`, no self-follow already enforced).
- Follow and unfollow will also write an event through the outbox (see step 4), so design the repository method
  like `TryMarkUploadedAsync`: change + outbox row in one statement.

### 4. Famous branch (together)
Decided: `famousFlag:{id}` has a **1-day TTL as a safety net**; the primary mechanism is event driven.
- Follow/unfollow publishes a **trigger event** ("followers of X changed") through the same outbox.
  Never a delta: standard queues deliver duplicates and out of order, so the consumer **recomputes** from Postgres.
- Recompute with a **bounded count**: `SELECT count(*) FROM (SELECT 1 FROM user_follows WHERE following_id = @id LIMIT 10001)`.
- **Coalesce bursts** with a short-lived key per account (`SET NX EX`) so a hot account gets one evaluation, not thousands.
- **Hysteresis**: famous above 10,000 followers, back to normal only below ~9,000 (proposed, not confirmed).
- On a flip to famous: backfill `famousFollowing:{user}` for the account's existing followers, bootstrap its window.
  On a flip back: reverse it. Rare, and an edge case worth a test.
- The `FeedAggregatorWorker` decides famous vs normal (not the `PhotoWorker`). Famous accounts write only their own
  window (`IFeedWindows.AddToFamousWindowAsync`, already built); normal accounts fan out (`FanOutToFollowers`, built).
- Until this exists, every account fans out to all its followers.

### 5. Minimal frontend (agent)
- Direct-to-S3 upload with the pre-signed URL, and infinite scroll over the cursor. Small and disposable.

### 6. Benchmark and observability (agent)
Several claims are reasoned or sampled once, not measured:
- Fan-out time vs follower count (1K, 10K) against the 60 s visibility timeout; pipelined batch of 1000 guarded writes.
- The follower page query at depth (run `EXPLAIN` too), and Postgres CPU while fanning out.
- Outbox relay throughput and `SKIP LOCKED` behavior with several replicas, through PgBouncer.
- `Pollers` x `MaxMessages` vs the PgBouncer pool (default pool size 20).
- Metrics, traces and correlation ids across API -> SQS -> workers (required by `AGENTS.md`, not done).

## Small leftovers (any time)
- Expire stuck `Pending` photos (client never uploaded) and delete old `photo_upload_requests` rows (`created_at` index).
- Pin image versions in `docker-compose.yml` and the test fixtures (`floci`, `aws-cli`, `pgbouncer`, `redis`, `postgres`).
  Note `Floci.Testcontainers.Aws` 1.1.0 needs Testcontainers core 4.16.0; keep every Testcontainers module on 4.16.0.
- Set a DLQ retention longer than the source queue in `infra/bootstrap-aws.sh` (expiry counts from the original enqueue time).
- Write short ADRs in `docs/adr/`: transactional outbox, famous window with guarded writes, score = microseconds.
- Delete `src/Instagram.PhotoWorker/Worker.cs`: unused placeholder that still holds the owner's Portuguese notes
  (move the notes somewhere first if they are worth keeping).
- Update the vault: `famousPosts` is now a write-maintained sorted set (not `DEL` + 24h TTL), and the feed score is the
  creation time in microseconds, not `photoId`. Also fix the DSL edge `worker1 ~> sqs2` to 100% (the aggregator now decides).
- Content type validation needs an S3 `HeadObject` (the event only carries size). Decide if it is worth one call per photo.
- Search by title (`GET /photos?title=`) and download (`GET /photos/{id}/download`): the trigram index exists, endpoints do not.
- Local database still holds test rows from the manual end-to-end runs (users `E2E*`, a few photos, outbox rows).

## Decisions already made
- .NET 10, one solution: hosts `Api`, `PhotoWorker`, `FeedWorker` over `Domain` / `Application` / `Infrastructure`.
- floci is the default emulator (config-only endpoint; LocalStack Hobby is plan B). Redis and Postgres stay plain containers.
- EF Core for writes; Dapper reserved for the hot feed read. Conditional `ExecuteUpdate`/SQL, never load-modify-save.
- Depend on interfaces; handlers never take `IServiceScopeFactory`. Workers use singleton services over `IDbContextFactory`.
- Business rules live in the domain (`Photo.EvaluateUpload`); use cases only load, persist the verdict and publish via outbox.
- Standard SQS queues: at least once, unordered. Every consumer is idempotent; every queue has a DLQ.
- Redis: guarded Lua writes (never create a window), bounded newest-50 windows, "inactive" = no feed key.
- Redis stays plain (not a managed variant) but must stay ElastiCache compatible (no `CONFIG`, endpoint via config).
- Famous flag TTL: 1 day (safety net behind follow events).

## Assumptions still waiting for your confirmation
- Window sizes: 50 for feeds and for famous windows.
- Feed TTL: 7 days, refreshed on read.
- Follower page size: 1000 per page and per Redis batch.
- Hysteresis thresholds: 10,000 up, 9,000 down.
- Read replica for the follower page and the famous count later; primary for confirmation and rebuild.

## Known limits (deliberate, for now)
- The outbox relay has head-of-line blocking: one unpublishable row blocks the ones after it and is retried forever.
  Fix when needed with an attempts counter and a failed state. Delivery is at least once.
- Relay adds up to its poll interval (1 s) of latency before an event leaves.
- Lua scripts hit one key each; a clustered Redis would need batches grouped by hash slot (single node is fine).
- `RespResult` (newer StackExchange.Redis API) returns leased buffers; callers dispose them.
- Raw SQL in `PhotoRepository.TryMarkUploadedAsync` and `FollowerReader` is not compile-time checked; tests cover it.

## Resume checklist
```bash
cd instagram-backend
docker compose up -d                 # floci, postgres, pgbouncer, redis, aws-bootstrap (recreates bucket and queues)
dotnet build && dotnet test          # expect 0 warnings; 26 + 66 tests
DOTNET_ENVIRONMENT=Development dotnet run --project src/Instagram.PhotoWorker
DOTNET_ENVIRONMENT=Development dotnet run --project src/Instagram.FeedWorker
```
Migrations: `dotnet tool run dotnet-ef migrations add <Name> --project src/Instagram.Infrastructure --startup-project src/Instagram.Infrastructure --output-dir Persistence/Migrations`
(direct to Postgres on 5432, never through PgBouncer). Stop background workers by PID with `pgrep -f "[I]nstagram.FeedWorker"`.
