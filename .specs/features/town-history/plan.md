# Plano: a cidade conta o que viveu (#827)

## Problema

Fundação, fome, surto, técnica nova e partidas ficam só no log. A conta de significância pesa quantas pessoas o evento cita, e o que
muda a cidade inteira cita uma ou nenhuma. Além disso, um fato sem pessoas nunca viraria relato: a conversão espera a morte da última
testemunha.

## Decisões

| Decisão | Escolha | Descartado |
|---|---|---|
| Que evento é de que cidade | o registro de marcos da #125 (`SocietyMilestones`) | outra tabela de eventos |
| Peso e corte | bloco `TownHistory` do cenário, conferido ao carregar; o corte é o que já existia | número no código |
| O que é fome da cidade | ao menos 3 casos no ano **e** 2% da cidade (5% nas partidas) | só a contagem: três mortes seriam fome numa capital |
| De quem é o número do evento | a tabela da gravação (`EventPeople`, #969) | uma segunda lista em `FactPeople` |
| Fome, sede e partidas | contadas no ano (`WorldState.TownYear`) e fechadas na virada por `town-history`: um fato, com a contagem | um fato por morte: a crônica viraria obituário |
| Tamanho | na série, pesa mais quanto maior a parte da cidade atingida | peso fixo |
| Quem conta | a cidade, desde a hora seguinte, pelo mesmo caminho dos outros relatos | esperar a morte das testemunhas |
| Quem esquece | o cânone da cidade, pelo menor peso | prazo próprio |
| Fundação sem evento | o sistema que funda grava o fato direto; o evento é da #113 | esperar a #113 |
| Mundo salvo antes | `Towns` ausente: nada muda, nem o hash | ligar em mundo antigo |
| Morte de fome de uma pessoa | continua sendo lembrada por si, além da fome do ano | esconder as mortes atrás da soma |

## Critérios

1. Numa cidade-filha com fome e partidas, `SocietyTaleQuery` traz a fundação e a fome; a cidade-mãe não as conta.
2. Par de mutação: sem `Towns`, nada disso é contado.
3. A fome do ano é um fato só, com contagem e datas; menos que o mínimo, em número ou em parte da cidade, não é fome; o ano seguinte começa do zero.
4. Surto e técnica entram uma vez; o surto cita o primeiro doente, e não a pessoa de número igual ao da doença.
5. Cidade absorvida no meio da fome: quem a absorveu conta, o fato guarda onde foi, e a parte atingida é a dos moradores de lá.
6. A fundação entra na biografia de quem fundou, e a cidade não a conta duas vezes quando essa pessoa morre.
7. Cânone cheio despeja o relato mais leve.
8. O que acontece no meio da hora também é contado.
9. Salvo no meio da fome, o mundo reabre com o mesmo hash e chega ao mesmo fato. Tirados os dois campos novos, o mundo reabre com o hash de quem nunca os
   teve, em JSON e no formato do save.
10. Cenário com marco, número ou campo errado é recusado com o nome do campo; sem o bloco, a cidade não conta. Pacotes podem somar regras.
11. A cidade fundada por qualquer dos dois sistemas conta a fundação, com ou sem evento no log.
12. Fatos por ano, tamanho do mundo salvo e custo do motor medidos antes e depois.
13. Na janela da cidade, o relato do ano ("A fome matou várias pessoas no mesmo ano") não se confunde com o de uma pessoa e não entrega a contagem verdadeira.

## Estado salvo e hash

Campos novos, ausentes quando vazios: `HistoryRules.Towns` e `TownYear`. Mundo novo com história ligada muda de hash. Se algum
golden mudar, os valores antigos ficam e a diferença vai no PR, à espera da vez na fila.
