# Custo e tamanho do estado persistido (#156)

> O que uma gravação custa, quanto o mundo pesa em disco e o que impede os dois de crescer calados. Formato: ADR-0006 e ADR-0023.
> Baselines em `tests/baselines/`. Custo do tick: [wake-cost](wake-cost.md).

## Gravação fora do fio do mundo

Na fronteira, `PositionalSnapshot.Freeze` copia o mundo daquele tick numa serialização só (~20 ms a 1.000 pessoas, ~90 ms a 5.000).
A codificação, a compressão e os dois hashes correm ao lado dos ticks seguintes. A transação entra depois, sempre na mesma ordem e na
thread de quem chama. O bloco é byte a byte o da gravação parada: `ConcurrentSnapshotWriteTests` compara os dois com ticks no meio.

- `PersistentWorldRunner.Run`: confirma na fronteira seguinte ou no fim. `Snapshot`: tudo na hora, como antes.
- API ao vivo: `SavedWorldLibrary.SaveDaily` congela na virada do dia e `TickLoopService` confirma no ciclo em que a codificação acabou.
  Salvar à mão, renomear, reabrir e desligar confirmam antes o que falta.
- **Troca**: se o processo cair entre a virada e a confirmação, perde-se a gravação daquele dia. O banco nunca fica com meia linha.
- O log de eventos: o repositório guarda o pool de tipos e solta do contexto o que já gravou. Antes relia o log inteiro a cada gravação
  e mantinha na memória todo bloco e todo evento da vida do mundo.

Vila padrão, 10 anos, gravação mensal em arquivo (2 pares alternados), no fio do mundo:

| | antes | depois |
|---|---|---|
| parcela do tempo em persistência | 21,7% / 22,4% | **8,1% / 8,9%** |
| por gravação | 49 ms | 16 ms |
| transação | 14,7 ms | 6,0 ms |
| memória no fim | 69 MB | 54 MB |

Gravação diária em avanço rápido (1 ano): 75,8% → 66,7%. Um dia de vila simula em 8 ms e codifica em ~16 ms: aí a fila é a codificação.

## Réguas

| Baseline | O que prende | Folga |
|---|---|---|
| `snapshot-cost.json` | por gravação, a 1.000 e 5.000: bytes do bloco e bytes trabalhados por seção (determinístico), tempo contra um padrão da própria máquina e alocação | no `SnapshotCostRatchet` |
| os campos `Freeze*` e `PendingPeakBytes` dele (#947) | só a espera do mundo: bytes e tempo com ele parado, e o pico de memória do congelamento ao bloco pronto (a cópia e a codificação do arquivo frio ficam de fora) | no `SnapshotCostRatchet` |
| `snapshot-plateau.json` | anos 50–100 de 20 séculos: nível por pessoa viva e inclinação de cada seção, e relações por pessoa | 0,1% do nível por ano ou 3 erros padrão entre seeds |
| `bytes-per-npc-year.json` | disco por pessoa viva por ano, anos 4–10, 20 seeds e a 42 | 10% por seed |

O teto do cenário (`MaxBytesPerNpcPerYear`, 17.000) é a pior das 20 seeds mais 10%. Era 80.000. Os três primeiros anos ficam fora: as
relações da vila ainda se formam. `PerfRules.MaxBytesPerAliveNpcPerYear` segue em 80.000 porque entra no hash do mundo.
Cada régua tem par de mutação: dobrar o trabalho de uma seção, desligar o arquivo frio e dobrar as relações reprovam.

Regravar é ato de propósito: `LW_RECORD_SNAPSHOT_COST` (`=wait` grava só os campos da espera), `LW_RECORD_SNAPSHOT_PLATEAU`, `LW_RECORD_BYTES_PER_NPC_YEAR` (`=1`, com o teste
`Record_*` ou o do platô).

## O que crescia com a idade do mundo

- **Ficha criminal, lembrança de lugar vazio e saber de quem foi embora**: linhas de quem já estava no arquivo frio, que ninguém lia.
  Saem com a pessoa (`WorldState.ForgetBooksOf`). `ArchivedBooksTests` roda os dois mundos lado a lado: a única diferença são as linhas.
- **Arquivo frio**: um resumo de ~0,4 KB por morto, para sempre. É o registro civil do mundo (genealogia, homenagem no nome). Horizonte
  aqui é retenção de histórico: decisão do dono.
- **Mortos à espera do arquivo**: 0,7 por vivo depois do ano 70, tão pesados quanto um vivo (~4 KB). Ficam 10 anos, ou enquanto algum
  vivo os cita. Estável.

## Medido e não feito

- **Pessoa limpa reaproveitada**: nenhuma das 1.000 ou 5.000 fica igual por um dia, nem por 30. Não há o que reaproveitar.
- **Decaimento preguiçoso das relações**: o esfriamento virou semanal e custa 0,11% do tick. Ele depende do parentesco da semana e apaga
  pares, então não tem forma fechada. Calculado na leitura, o bloco de hoje teria de sair igual: o diff não encolhe sem mudar o formato.
- **Colunas numéricas** para relações e pessoas: mudam o formato em disco. Proposta e números na issue #885, à espera do dono.
