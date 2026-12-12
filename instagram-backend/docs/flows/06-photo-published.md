# 06. Foto confirmada: fan-out ou janela famosa

Já existe em parte (`FanOutToFollowers`, `IFeedWindows.AddToFamousWindowAsync`). O que muda é a decisão no `FeedWorker`.

```mermaid
flowchart TD
    E["feed-aggregator: foto de B confirmada"] --> F{"B é famosa?<br/>famousFlag:B, miss -> users.is_famous"}
    F -->|sim| W["ZADD guardado em famousPosts:B<br/>(janela de 50, TTL 24 h)"]
    F -->|não| FO["FanOutToFollowers<br/>(páginas de 1000, ZADD guardado em feed:{seguidor})"]
```

## Leitura (já existe)

`GET /feed` junta `feed:{A}` com `famousPosts:{X}` para cada X em `famousFollowing:{A}`, deduplica e pagina.
Janela famosa fria: hoje vai ao Postgres; o refill single-flight é da etapa 4.
