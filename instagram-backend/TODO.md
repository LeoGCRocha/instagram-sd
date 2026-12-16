# TODO

Last updated: 2026-12-12. Read `AGENTS.md` first: it holds the rules, the design decisions and how to run things.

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

Last test run (2026-12-12): 38 domain tests all passing; 84 integration tests, 80 passing. The 4 failures are in
`S3UploadUrlSignerTests` and `S3ToSqsNotificationTests` (a 1-second expiry mismatch, and floci answering "bucket must be
addressed using the specified endpoint"). No AWS or Messaging file was touched by the feed work; floci is not pinned
(see leftovers). Build has 0 warnings (warnings are errors).

**What does NOT exist yet:** a way to get users and follows in. `POST /photos` and `GET /feed` exist, but users and
follows are still seeded with SQL, and nothing writes `famousFollowing:{userId}` (steps 3 and 4). Feeds are created by a
rebuild on the first read (`GET /feed` without a cursor), so fan-out only writes to users who have opened their feed.

## Next steps (in order)

### 1. `POST /photos` — DONE (2026-12-08)
- Idempotent insert in ONE statement: `photo_upload_requests` first (`ON CONFLICT DO NOTHING`), the photo only
  `FROM req`, so a loser writes nothing; a second query fetches the winner. Unknown owner = FK violation `23503`.
- Same key + different body -> 422; 201 on create, 200 on replay (URL re-signed every time, never stored).
- `S3UploadUrlSigner`: SigV4 PUT, Content-Type signed, 10 min TTL, endpoint from `Aws:PublicServiceUrl`.
- Identity is a temporary `X-User-Id` header (`PhotoEndpoints.CurrentUser`), replace when auth exists.
- Not yet run by hand on the compose stack (curl POST -> PUT -> photo `Uploaded`).

### 2. Step 3c: feed rebuild and `GET /feed` — DONE (2026-12-12), measurements pending
Read path (hot path: famousFollowing + personal window in 1 Redis round trip, famous windows pipelined in 1, photo bodies
from the Redis photo cache with Postgres only for misses):

```text
GET /feed ─▶ GetFeed ─▶ IFamousFollowingReader (SMEMBERS) + IFeedWindowReader (ZSET page, ZCARD, empty marker, TTL refresh)
                     ─▶ famous windows (one IBatch, 2 commands per account)
                     ─▶ miss and no cursor: IFeedRebuilder (lock, sentinel, newest 50 from Postgres, drop sentinel)
                     ─▶ FeedMerge.Page (pure) ─▶ window exhausted or cold: IFeedPhotoReader.GetPageAsync (Postgres keyset)
                     ─▶ hydrate: CachedFeedPhotoReader (photo:{id}, GET per key in a batch) ─▶ FeedPhotoReader.GetItemsAsync
```

Decisions taken while building it:
- **Rebuild protocol** (closes a race, order matters): short single-flight lock (`SET NX PX`, never released, it expires) ->
  create the key with a sentinel member FIRST -> read the newest 50 from Postgres -> `ZADD` (idempotent) -> drop the sentinel
  (on failure delete the key). A photo committed before the read is in the query; one committed after it fires an event
  whose guarded write finds the key already there. The rebuild must read the PRIMARY, never a replica.
- Only the top of the feed (no cursor) builds a window. A deep scroll with no window reads Postgres directly and creates nothing.
- Empty feed: a ZSET cannot be empty, so the rebuild leaves no key and writes `feedEmpty:{userId}` for 30 s (negative marker).
  Cost: a first photo can take up to 30 s to show for a user who was empty a moment ago.
- Feed TTL 7 days, refreshed on read, never on write. Famous windows keep their own 24 h TTL; reading does not extend it.
- Cursor: opaque base64url of `(score, photoId)`, `FeedCursor` in Domain. The same cursor drives the Redis windows and the
  Postgres keyset `(created_at, id) < cursor` (strict `<`: newest first, and the cursor item was already shown).
- `FeedMerge.Page` is pure and unit-tested (filter by cursor, dedupe by photo id, sort `(Score, PhotoId)` desc, take `limit`).
- Page size: the use case asks every source for `limit + 1`; the extra entry tells whether anything older exists.
- Deep pages use `FeedPhotoReader.GetPageAsync` with `CROSS JOIN LATERAL` (one short index seek per followed account, `LIMIT`
  per account and at the end). A plain join reads the whole history of every followed account. Written up in the vault:
  `Concepts/Keyset Pagination with LATERAL.md`. Two SQL strings (first page, next page), not `(:c IS NULL OR ...)`.
- Photo bodies are cached cache-aside in Redis (`photo:{id}`, JSON, TTL 24 h) by `CachedFeedPhotoReader`, a decorator over
  `IFeedPhotoReader` (`AddFeedPhotoCache()`); `GetFeed` does not know it exists. One `GET` per key in a batch (no `MGET`, so
  every command touches one key). Redis failures degrade to Postgres. No negative entries.
  This deviates from the design (the vault does not list `photo:{id}`): record it in the vault and an ADR.
- Tests: `FeedMergeTests`, `FeedCursorTests`, `GetFeedTests`, `FeedRebuilderTests`, `GetFeedEndpointTests`,
  `CachedFeedPhotoReaderTests` (real Postgres and Redis). `PostPhotosEndpointTests` now sets `ConnectionStrings:Redis`
  because the API host requires it.

Follow-ups for this step:
- **Measure.** Run `EXPLAIN (ANALYZE, BUFFERS)` on `FirstPageSql` and `NextPageSql` with real volume (users following 10, 200,
  5,000 accounts) and benchmark the hot path against ~600 reads/s. The plans checked so far were on an empty table.
- **Famous fetch volume.** Every famous account contributes up to `limit + 1` entries, about 1.4 KB each; 100 accounts is
  roughly 140 KB per read. Use the personal page's `limit`-th score as a lower bound for the famous reads, and cap the
  famous accounts per read (enforced where `famousFollowing` is written).
- **Cold famous window** (`Exists == false`) currently sends the whole page to Postgres. Replace with the single-flight refill (step 4).
- **Read replica** for the deep keyset query only (never for the rebuild).
- Run the endpoint by hand on the compose stack (`curl` with `X-User-Id`).

### 3. Follow and unfollow API, minimal user creation (agent)
- Plain CRUD over `user_follows` (unique `(follower_id, following_id)`, no self-follow already enforced).
- Follow and unfollow will also write an event through the outbox (see step 4), so design the repository method
  like `TryMarkUploadedAsync`: change + outbox row in one statement.

### 3b. Flow 03, `follow-changed` consumer — scaffolded (2026-12-15), owner part pending
- Done: `HandleFollowChanged` (branch table), Redis/Postgres adapters, `FollowChangedConsumer` in the FeedWorker, `became-famous` queue + outbox type. 6 handler tests green.
- **Owner:** `FamousTransitions.TryMarkFamousAsync` (the flip + outbox row, one statement). `FamousTransitionsTests` are red until then.
- Done (2026-12-15): `TryMarkFamousAsync`; flow 04 backfill (`BackfillFamousFollowing`, `BecameFamousConsumer`, one page per message,
  flag set before the first page); guarded `famousFollowing` writes; per-user rebuild on read (sentinel `_`, lock, TTL 7 days).
  Decisions are in `docs/flows/04-became-famous.md`. Flow 05 done too (`TryMarkNormalAsync` below 9,000,
  `RevertFamousFollowing`, `BecameNormalConsumer`, queue `became-normal`; feeds are dropped and rebuild on read). Not done: `famousPosts`
  refill, a cap enforced on write, the backfill's own "is it still famous?" check (the revert chain has it).
- Open: `FamousPolicy.IsFamous` uses `> 10,000`, flow 03 says `>= 10,000`; pick one. Nothing consumes `became-famous` yet (flow 04). Re-run the compose bootstrap to create the queue.

### 4. Famous branch (together)
- **Nothing writes `famousFollowing:{userId}` yet** (the read path only consumes it; tests seed it by hand). Follow/unfollow
  and the flip to famous must maintain it, with a cap on how many famous accounts one user keeps (see the fetch volume note).
- **Famous window refill** (`famousPosts:{id}`, TTL 24 h): single-flight rebuild from Postgres. Until then a cold window is
  served from Postgres.
- Follow/unfollow should also clear `feedEmpty:{userId}` so a new follow shows up before the 30 s marker expires.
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
- Write short ADRs in `docs/adr/`: transactional outbox, famous window with guarded writes, score = microseconds,
  feed rebuild with sentinel and empty marker, photo body cache as a decorator (`photo:{id}`).
- Fix the 4 failing AWS tests (`S3UploadUrlSignerTests`, `S3ToSqsNotificationTests`): the expiry assertion is off by one
  second (601 vs 600), and floci rejects the bucket addressing. Pin the floci image first.
- Fix `RedisFamousFollowingReader`: `Guid.Parse` throws on a malformed member; skip those with `Guid.TryParse`.
- Delete `src/Instagram.PhotoWorker/Worker.cs`: unused placeholder that still holds the owner's Portuguese notes
  (move the notes somewhere first if they are worth keeping).
- Update the vault: add `photo:{id}` (cached photo bodies, decorator) and the feed rebuild/empty-marker rules to the design notes.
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

- Empty feed marker (`feedEmpty`, 30 s) can hide a user's first photo for that long.
- Famous windows are fetched per account with `limit + 1` entries (volume grows with the famous accounts a user follows).
- The `GET /feed` identity is the temporary `X-User-Id` header, same as `POST /photos`.

## Resume checklist
```bash
cd instagram-backend
docker compose up -d                 # floci, postgres, pgbouncer, redis, aws-bootstrap (recreates bucket and queues)
dotnet build && dotnet test          # expect 0 warnings; 38 + 84 tests (4 AWS tests known failing, see leftovers)
DOTNET_ENVIRONMENT=Development dotnet run --project src/Instagram.PhotoWorker
DOTNET_ENVIRONMENT=Development dotnet run --project src/Instagram.FeedWorker
```
Migrations: `dotnet tool run dotnet-ef migrations add <Name> --project src/Instagram.Infrastructure --startup-project src/Instagram.Infrastructure --output-dir Persistence/Migrations`
(direct to Postgres on 5432, never through PgBouncer). Stop background workers by PID with `pgrep -f "[I]nstagram.FeedWorker"`.
