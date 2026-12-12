# 05. Volta ao normal

Espelho do 04, com histerese: só volta abaixo de ~9.000 seguidores (proposto, não confirmado).

```mermaid
flowchart TD
    V["❓ UPDATE users SET is_famous = false<br/>+ INSERT outbox 'became-normal' {B}<br/>WHERE id = B AND is_famous AND follower_count < 9000"]
    V -->|1 linha| Q[SQS] --> W["Consumidor paginado {B, cursor}"]
    W --> S["❓ SREM famousFollowing:{seguidor} B"]
    S --> F["❓ e os feeds dos seguidores? Os posts recentes de B<br/>estavam só em famousPosts:B"]
```

## Em aberto

- ❓ O `UPDATE` (escrever e conferir).
- ❓ Depois da volta, os posts recentes de B não estão em nenhum `feed:{seguidor}`. Mesclar (como no follow), apagar os
  feeds, ou aceitar a lacuna?
- ❓ Corrida entre uma virada e a volta em sequência rápida (04 e 05 em voo ao mesmo tempo).
