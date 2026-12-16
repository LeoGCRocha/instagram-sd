# 05. Volta ao normal

Espelho do 04, com histerese: famosa a partir de 10.000 seguidores, só volta abaixo de 9.000 (confirmado). A faixa entre os
dois evita que uma conta perto do limite vire e desvire a cada follow, disparando um backfill completo a cada vez.

```mermaid
flowchart TD
    U["Evento unfollow {A, B}<br/>(só unfollow baixa a contagem)"] --> V
    V["UPDATE users SET is_famous = false<br/>+ INSERT outbox 'BecameNormal' {B}<br/>WHERE id = B AND is_famous AND follower_count < 9000<br/>(UM statement, depois de TryMarkFamousAsync devolver false)"]
    V -->|1 linha| Q[SQS became-normal] --> W
    V -->|0 linhas| N[nada: caso comum]
    W["Consumidor: mensagem {B}<br/>SET famousFlag:B 0 ANTES de ler"] --> R{"B é famosa de novo<br/>no Postgres?"}
    R -->|sim| X["não escreve nada"]
    R -->|não| P["laço: página de seguidores de B (1000, keyset)"]
    P --> S["SREM famousFollowing:{seguidor} B<br/>DEL feed:{seguidor}<br/>(dois pipelines de 1000 comandos)"]
    S --> C{"página cheia?"}
    C -->|sim| P
    C -->|não| F["fim"]
```

## Decisões (implementado em 2026-12-15)

- **Feeds: apagar e reconstruir.** Depois da volta, os posts recentes de B estavam só em `famousPosts:B`, então nenhum
  `feed:{seguidor}` os tem. Mesclar custaria uma escrita por seguidor, inclusive os inativos. Apagar custa um `DEL` por
  seguidor, e só quem volta paga o rebuild (single-flight, a partir do Postgres). A histerese mantém a virada rara.
  Ficar com a lacuna foi descartado.
- **`famousFollowing` continua "construído".** `SREM` só tira B; o sentinela `_` fica, então o set não reconstrói à toa.
- **Corrida entre virada e volta.** O consumidor consulta `users.is_famous` no Postgres (não o cache) antes de começar; se B voltou a ser
  famosa, não escreve nada. A checagem não é atômica com as escritas: uma página pode escapar, e o TTL de
  7 dias com o rebuild por usuário corrige. O backfill (04) ainda não faz a checagem inversa.
- **Sem cadeia:** a volta só acontece abaixo de 9.000 seguidores, então uma mensagem percorre todas as páginas (~9 idas
  e voltas ao Redis, em pipeline). Sem cursor na mensagem e sem fork; uma reentrega só refaz escritas idempotentes.
- **Flag antes da 1a página**, pelo mesmo motivo do 04: um follow tratado a partir daí já segue o ramo normal.
