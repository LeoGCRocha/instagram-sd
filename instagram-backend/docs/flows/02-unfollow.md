# 02. Unfollow: `POST /users/{id}/unfollow`

Espelho do follow.

```mermaid
sequenceDiagram
    actor A as Usuário A
    participant API
    participant PG as Postgres
    participant R as OutboxRelay
    participant Q as SQS (follow-changed)
    A->>API: POST /users/B/unfollow
    API->>PG: UM statement:<br/>DELETE user_follows ... RETURNING<br/>UPDATE users SET follower_count - 1 (só se apagou)<br/>INSERT outbox {follower: A, following: B, kind: unfollow} (só se apagou)
    PG-->>API: apagado? (sim / não seguia)
    API-->>A: 204 (nos dois casos)
    R->>Q: publica
```

## Regras

- Não seguia, ou B não existe: nada é gravado, 204 (decidido: não vale uma consulta a mais).
- Self-unfollow: 400 (mesma regra de domínio do follow).
- O `DEL feed:{A}` **não** é feito pela API: se a API cair entre o commit e o `DEL`, o feed fica errado por 7 dias.
  Quem apaga é o consumidor, depois do commit (ver 03).
