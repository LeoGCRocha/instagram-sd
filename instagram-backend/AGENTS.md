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
- Emit structured logs, metrics, and traces with correlation ids across API, SQS, and workers.
- Keep nullable reference types on, warnings as errors, analyzers on.
- Write integration tests against real Postgres, Redis, and the AWS emulator (Testcontainers). Unit-test Domain and Application logic.
- Prefer small, deep modules with narrow interfaces over layers that only forward calls.

## Domain decisions (from the design)

- Ids are uuidv7. `Photo.status`: `pending | uploaded | error`, updated with a conditional update. `UserFollow` is unique on `(followerId, followingId)`.
- Famous account: more than 10K followers. Famous accounts skip fan-out; normal accounts fan out on write.
- Redis keys: `feed:{userId}` (ZSET, newest 50, trimmed with `ZREMRANGEBYRANK`), `famousFollowing:{userId}` (SET), `famousPosts:{accountId}` (TTL 24h, single-flight refill), famous flag cache with TTL. Skip fan-out writes to inactive users; they read from Postgres.
- Feed read: merge precomputed ids with famous posts, sort by id, return a cursor. Deep scroll uses keyset `(createdAt, id) < cursor` on Postgres.
- Event name is `PhotoUploaded` (the Mermaid high-level diagram says `PhotoReady`; the sequence diagrams win).

## AWS emulation

Default: **floci** (MIT, no account) on `localhost:4566`. Make the endpoint configuration-only so LocalStack (needs `LOCALSTACK_AUTH_TOKEN` in an untracked `.env`) or real AWS works without code changes. Run Postgres, PgBouncer, and Redis as plain containers.

- Create the queue before wiring bucket notifications. The emulator sends an `s3:TestEvent` without `Records`; `PhotoWorker` ignores it.
- Pre-signed URLs embed the SDK client's endpoint. Build them with a client whose endpoint the browser can reach (`localhost`), and set `ForcePathStyle`. Set `Protocol = Protocol.HTTP` on `GetPreSignedUrlRequest` locally; the SDK presigns `https` by default.
- Set `FLOCI_AUTH_VALIDATE_SIGNATURES=true` (off by default) so forged or tampered pre-signed URLs fail with 403.
- Enforce upload size and content type in `PhotoWorker` after the event, and verify them on real AWS; emulators do not prove those limits.
- S3 event keys arrive URL-encoded; decode before use.

## Working agreements

- Before using a library API, check current docs (Context7).
- Cover each owner-implemented path with a failing test first when asked to scaffold it.
- Record non-obvious decisions as short ADRs in `docs/adr/`.
- Report outcomes with evidence: command output for builds, tests, and benchmarks.
