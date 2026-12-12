# 03. Consumidor de `follow-changed`

Recebe `{follower: A, following: B, kind}`. Roda no `FeedWorker`. Faz duas coisas independentes e idempotentes:
o lado de A (o feed de quem seguiu) e o lado de B (B virou famosa?).

```mermaid
flowchart TD
    E["Evento {A, B, kind}<br/>pode vir duplicado e fora de ordem"] --> F{"B é famosa?<br/>famousFlag:B, miss -> users.is_famous"}

    F -->|sim, follow| S1["SADD famousFollowing:A B"]
    F -->|sim, unfollow| S2["SREM famousFollowing:A B"]
    F -->|não, follow| M["Mescla: últimas 50 fotos de B (Postgres)<br/>ZADD guardado em feed:A (só se a chave existir)<br/>corta para 50<br/>DEL feedEmpty:A"]
    F -->|não, unfollow| D["DEL feed:A<br/>(rebuild na próxima leitura)"]

    S1 & S2 & M & D --> V
    V["UPDATE users SET is_famous = true<br/>+ INSERT outbox 'became-famous' {B}<br/>WHERE id = B AND NOT is_famous AND follower_count >= 10000<br/>(UM statement)"]
    V -->|1 linha| BF["-> 04-became-famous.md"]
    V -->|0 linhas| V2["❓ UPDATE da volta ao normal (< 9000)<br/>-> 05-became-normal.md"]
    V2 -->|0 linhas| N[nada: caso comum]
```

## Por que é seguro

- Cada passo depende do estado atual (Postgres), não do conteúdo do evento além dos ids.
- `SADD`, `SREM`, `ZADD` guardado e `DEL` repetidos dão o mesmo resultado.
- `feed:A` ausente na mescla: nada acontece, e o rebuild da próxima leitura já vê o follow (o handler roda depois do commit).

## Perguntas menores

- ❓ Leitura de B na corrida: A segue B enquanto B vira famosa. O lado de A leu "normal" e mesclou; o backfill (04) vai
  incluir A porque A já está em `user_follows`. Confirmar com um teste.
