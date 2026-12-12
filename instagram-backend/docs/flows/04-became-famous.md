# 04. Virada para famosa

Disparado pela linha `became-famous {B}` gravada junto com o `UPDATE` (ver 03). Se o worker cair antes do commit, nada
mudou e a reentrega refaz; depois do commit, o evento sai com certeza.

```mermaid
flowchart TD
    O["outbox: became-famous {B}"] --> Q[SQS] --> W
    W["Consumidor: mensagem {B, cursor}"] --> P["1 página de seguidores de B<br/>(1000, keyset por follower_id > cursor)"]
    P --> S["SADD famousFollowing:{seguidor} B<br/>(pipeline, 1000 comandos)"]
    S --> C{"página cheia?"}
    C -->|sim| N["publica {B, cursor: último id}"]
    C -->|não| F["fim: SET famousFlag:B 1 EX 1 dia<br/>❓ bootstrap de famousPosts:B"]
```

Cada mensagem processa uma página e termina rápido, longe do visibility timeout de 60 s. O `SADD` é idempotente, então
reprocessar uma página não quebra nada.

## Em aberto

1. **Encadeamento.**
   - Cai antes de publicar a próxima: a mensagem não foi apagada, volta após o visibility timeout e refaz a página
     (`SADD` em SET é idempotente). A cadeia só atrasa. **Resolvido.**
   - ❓ Publica a próxima e cai antes de apagar a atual: a cadeia se bifurca (cada página dali em diante é feita 2x).
     O resultado fica correto; o custo dobra. Aceitar, ou cortar com `SET NX` por página (`B:cursor`)?
2. ❓ **Foto durante o backfill.** Com `is_famous = true`, uma foto nova de B vai só para `famousPosts:B`. Seguidores ainda
   não preenchidos não têm B em `famousFollowing`: deixam de ver a foto até o backfill chegar neles?
3. ❓ Bootstrap da janela `famousPosts:B` (newest 50 de B) e invalidação do `famousFlag:B`.
