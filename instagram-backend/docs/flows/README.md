# Fluxos: follow, unfollow e contas famosas

Base para implementar a etapa 3 e 4 do `TODO.md`. Cada arquivo descreve um fluxo; `❓` marca o que ainda está em aberto.

| Arquivo | Fluxo | Estado |
|---|---|---|
| [01-follow.md](01-follow.md) | `POST /users/{id}/follow` | decidido |
| [02-unfollow.md](02-unfollow.md) | `POST /users/{id}/unfollow` | decidido |
| [03-follow-changed-handler.md](03-follow-changed-handler.md) | consumidor do evento de follow (lado de A e de B) | decidido |
| [04-became-famous.md](04-became-famous.md) | virada para famosa (backfill paginado) | 2 perguntas abertas |
| [05-became-normal.md](05-became-normal.md) | volta ao normal | aberto |
| [06-photo-published.md](06-photo-published.md) | foto confirmada: fan-out ou janela famosa | decidido (já existe em parte) |

## Princípios decididos

- **Uma operação SQL** faz a mudança, o `follower_count` e a linha do outbox. `ON CONFLICT DO NOTHING`: repetir não muda nada.
- **Evento avisa, consumidor recalcula.** O evento leva só os ids (`follower`, `following`, `kind`), nunca a contagem.
- **Handler level-triggered.** Decide pelo `follower_count` atual, então duplicados e fora de ordem chegam ao mesmo resultado.
  Sem `SET NX EX` e sem tabela de idempotência.
- **Virada detectada por `UPDATE` condicional** (`WHERE is_famous = false`): só um worker recebe 1 linha.
  O mesmo statement grava o evento da virada no outbox (padrão do `TryMarkUploadedAsync`).
- **Fonte da verdade: `users.is_famous`** no Postgres. `famousFlag:{id}` no Redis é cache (TTL 1 dia como rede de segurança).
- **Efeitos no Redis sempre depois do commit**, feitos por um consumidor, nunca pela API.

## Chaves Redis envolvidas

| Chave | Tipo | Papel |
|---|---|---|
| `feed:{userId}` | ZSET | feed pessoal, até 50 itens, TTL 7 dias renovado na leitura |
| `feedEmpty:{userId}` | string | marcador de feed vazio, 30 s |
| `famousFollowing:{userId}` | SET | contas famosas que o usuário segue |
| `famousPosts:{accountId}` | ZSET | janela de posts da conta famosa, TTL 24 h |
| `famousFlag:{accountId}` | string | cache de `users.is_famous`, TTL 1 dia |

## Limites aceitos

- Unfollow de conta normal: uma foto de B pode reaparecer uma vez se um fan-out estiver em andamento.
- `UPDATE follower_count` numa celebridade serializa na mesma linha. Medir na etapa 6; contador fatiado se precisar.
