# Plano: a cidade conta o que viveu (#827)

## Problema

Fundação, fome, surto, técnica nova e partidas ficam só no log. A conta de significância pesa quantas pessoas o evento cita, e o que
muda a cidade inteira cita uma ou nenhuma. Além disso, um fato sem pessoas nunca viraria relato: a conversão espera a morte da última
testemunha.

## Decisões

| Decisão | Escolha | Descartado |
|---|---|---|
| Que evento é de que cidade | o registro de marcos da #125 (`SocietyMilestones`) | outra tabela de eventos |
| Peso e corte | `HistoryRules.Towns` (`TownHistoryRules`), em dado; o corte é o que já existia | número no código |
| Fome, sede e partidas | contadas no ano (`WorldState.TownYear`) e fechadas na virada por `town-history`: um fato, com a contagem | um fato por morte: a crônica viraria obituário |
| Tamanho | na série, pesa mais quanto maior a parte da cidade atingida | peso fixo |
| Quem conta | a cidade, desde a hora seguinte, pelo mesmo caminho dos outros relatos | esperar a morte das testemunhas |
| Quem esquece | o cânone da cidade, pelo menor peso | prazo próprio |
| Fundação sem evento | o sistema que funda grava o fato direto; o evento é da #113 | esperar a #113 |
| Mundo salvo antes | `Towns` ausente: nada muda, nem o hash | ligar em mundo antigo |

## Critérios

1. Numa cidade-filha com fome e partidas, `SocietyTaleQuery` traz a fundação e a fome; a cidade-mãe não as conta.
2. Par de mutação: sem `Towns`, nada disso é contado.
3. A fome do ano é um fato só, com contagem e datas; menos que o mínimo não é fome; o ano seguinte começa do zero.
4. Surto e técnica entram uma vez; o surto cita o primeiro doente, e não a pessoa de número igual ao da doença.
5. Cidade absorvida no meio da fome: quem a absorveu conta, e o fato guarda onde foi.
6. A fundação entra na biografia de quem fundou, e a cidade não a conta duas vezes quando essa pessoa morre.
7. Cânone cheio despeja o relato mais leve.
8. O que acontece no meio da hora também é contado.
9. Salvo no meio da fome, o mundo reabre com o mesmo hash e chega ao mesmo fato. Mundo de antes reabre com o mesmo hash.
10. Fatos por ano, tamanho do mundo salvo e custo do motor medidos antes e depois.

## Estado salvo e hash

Campos novos, ausentes quando vazios: `HistoryRules.Towns` e `TownYear`. Mundo novo com história ligada muda de hash. Se algum
golden mudar, os valores antigos ficam e a diferença vai no PR, à espera da vez na fila.
