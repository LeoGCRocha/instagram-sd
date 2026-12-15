# 04. Virada para famosa

Disparado pela linha `became-famous {B}` gravada junto com o `UPDATE` (ver 03). Se o worker cair antes do commit, nada
mudou e a reentrega refaz; depois do commit, o evento sai com certeza.

```mermaid
flowchart TD
    O["outbox: became-famous {B}"] --> Q[SQS] --> W
    W["Consumidor: mensagem {B, cursor}<br/>1a página: SET famousFlag:B 1 EX 1 dia ANTES de ler"] --> P["1 página de seguidores de B<br/>(1000, keyset por follower_id > cursor)"]
    P --> S["SADD GUARDADO famousFollowing:{seguidor} B<br/>(só se o set existir; pipeline, 1000 comandos)"]
    S --> C{"página cheia?"}
    C -->|sim| N["publica {B, cursor: último id}"]
    C -->|não| F["fim da cadeia"]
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

## Decisões (implementado em 2026-12-15)

- **Flag no começo, não no fim.** Com o flag no fim, um follow cujo evento chega depois da página do seguidor (já
  passada) e antes do fim da cadeia seria tratado como follow normal, e o seguidor nunca ganharia B. Com o flag antes da
  1a página: follow commitado antes está numa página que a cadeia ainda vai ler; follow commitado depois é tratado com o
  flag já ligado e faz o próprio `SADD`.
- **`SADD` guardado.** Escrever num set que não existe criaria um set com 1 conta que parece completo. Quem não tem set
  reconstrói do Postgres na próxima leitura do feed (ver abaixo), então o backfill só escreve em sets já construídos.
- **Marcador "construído".** O set carrega o membro sentinela `_`. Sem ele, o leitor reconstrói: lock curto
  (single-flight), sentinela primeiro (cria a chave), consulta ao Postgres (contas famosas que o usuário segue, limite
  500), `SADD`. Usuário sem contas famosas fica só com a sentinela, então não reconstrói a cada leitura.
- **TTL de 7 dias**, renovado na leitura, nunca na escrita: usuário inativo expira e qualquer desvio se corrige sozinho.
- **Pergunta 1 (bifurcação da cadeia): aceita.** Custo dobrado nas páginas seguintes, resultado correto.
- **Pergunta 2 (foto durante o backfill): aceita.** Seguidor ainda não alcançado só vê a foto quando a cadeia chegar nele.
- **Pergunta 3: `famousPosts:B` não é preenchido aqui.** Janela fria continua lendo do Postgres até o refill single-flight
  (TODO etapa 4). `famousFlag:B` é ligado conforme acima.
