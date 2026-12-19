# 06. A confirmed photo: fan-out or famous window

The `FeedWorker` consumes the `feed-aggregator` event for a confirmed photo and picks one of two paths.

![From upload to feed](../diagrams/photo-upload.svg)

```mermaid
flowchart TD
    E["feed-aggregator: B's photo confirmed"] --> F{"Is B famous?<br/>famousFlag:B, miss -> users.is_famous"}
    F -->|yes| W["guarded ZADD into famousPosts:B<br/>(window of 50, 24 h TTL)"]
    F -->|no| FO["FanOutToFollowers<br/>(pages of 1000, guarded ZADD into feed:{follower})"]
```

## Reading

![Reading the feed](../diagrams/feed-read.svg)

`GET /feed` merges `feed:{A}` with `famousPosts:{X}` for every X in `famousFollowing:{A}`, deduplicates and pages.
A cold famous window is refilled single-flight from Postgres; whoever loses the lock reads Postgres for that request.
