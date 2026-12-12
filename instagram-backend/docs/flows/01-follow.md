# 01. Follow: `POST /users/{id}/follow`

A segue B. A API só grava; nenhum efeito no Redis acontece aqui.

```mermaid
sequenceDiagram
    actor A as Usuário A
    participant API
    participant PG as Postgres
    participant R as OutboxRelay
    participant Q as SQS (follow-changed)
    A->>API: POST /users/B/follow (X-User-Id: A)
    API->>PG: UM statement:<br/>INSERT user_follows ON CONFLICT DO NOTHING<br/>UPDATE users SET follower_count + 1 (só se inseriu)<br/>INSERT outbox {follower: A, following: B, kind: follow} (só se inseriu)
    PG-->>API: inserido? (sim / já seguia)
    API-->>A: 204 (nos dois casos)
    R->>PG: lê outbox (SKIP LOCKED)
    R->>Q: publica (at least once)
```

## Regras

- Self-follow: rejeitado (constraint já existe). B inexistente: FK `23503` -> 404.
- Já seguia: nada é gravado, nem contador nem outbox. Resposta igual (idempotente).
- O consumidor está em [03-follow-changed-handler.md](03-follow-changed-handler.md).

## Testes

- Follow repetido não incrementa `follower_count` duas vezes e grava só uma linha de outbox.
- Follows concorrentes de usuários diferentes em B: contagem final exata.
