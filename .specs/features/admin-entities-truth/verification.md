# Verificação independente: console de admin (issue #62, fatias A, B e C sem a parte do dono)

- **Commit verificado:** `9d813f48` (PR #852). O verificador não escreveu o código.
- **Veredito: PASS.** O N1 e os cinco FAILs anteriores (F1 a F5) estão corrigidos, e todos os critérios passam.
- **De onde vem cada prova:** critérios, custos e 66 mutações em `a06b2114` e `111b6d5b`; em `9d813f48`, só o que mudou desde então (correção do
  N1, fusão com a `main` e a #690, testes novos), com mais 16 mutações e as sondas por HTTP refeitas. Mutações e sondas foram desfeitas.

## Gate e suítes

| O quê | Onde | Resultado |
|---|---|---|
| `verify.sh` | CI, [gate](https://github.com/AlanEdward19/LivingWorld/actions/runs/51314937070/job/158523353169), `9d813f48` | verde; lint OK; Unit 7624 passaram, 0 falharam, 5 pulados |
| Integration inteira e baselines do mundo | CI, [integration](https://github.com/AlanEdward19/LivingWorld/actions/runs/51314937070/job/158523353759), `9d813f48` | verde; 859 de 859; baselines OK |
| `client-test.sh` | CI, [client](https://github.com/AlanEdward19/LivingWorld/actions/runs/51314937070/job/158523353809), `9d813f48` | verde; 1528 passaram, 0 falharam |
| `verify.sh` local | `111b6d5b` | saída 0; Unit 7504 passaram, 0 falharam, 5 pulados |
| Integration local: Admin, History, Narrative, WorldCreat, Contract | `111b6d5b` | 120 de 120 |

O CI testou o PR juntado com a `main` em `cc51bbb0`. No commit final o `verify.sh` e a integração inteira não rodaram nesta máquina, por ela estar cheia.

## N1, o FAIL anterior: corrigido
- Era: `GET /narratives/chronicles` sem token, com `periodEnd=18554258710081`, prendia a trava do tick para sempre.
- Agora `WindowedHistoryAggregator.cs` percorre só os anos com fato (`HistoryIndex.YearsBetween`). Com 20 mil fatos e 10 mil relatos, o
  mesmo pedido segura o tick por no máximo 49 ms.
- Procurei o mesmo defeito em 24 pedidos absurdos a `/narratives/*`, `/history/*` e `/admin/*` (menor e maior inteiro, `topK` máximo, busca
  de 6 mil letras). A pior espera foi 81 ms. Todos responderam 200, 400 ou 404.
- Mutações: voltar o laço ano a ano, tirar o primeiro ou o último limite, trocar a ordem, perder o último ano e tirar o filtro de tick
  reprovam (`An_absurd_window_costs_only_the_years_that_have_facts` e vizinhos).

## Fusão com a `main` (#690): a crônica segue no lugar certo
Sonda por HTTP, com a mesma pessoa e o mesmo número de fato nos vários mundos:

| Passo | Crônica no evento do console |
|---|---|
| Criar mundo, pela rota direta e pela assíncrona | aparece, sem texto de outro mundo |
| Criação recusada por seed repetida | não apaga as do mundo aberto |
| Carregar mundo salvo | começa sem nenhuma, como diz o plano; aparece na virada do mês |
| Saltar para uma linha filha e andar | aparece a da filha, nada da mãe |
| Voltar à mãe, que vive à parte o tempo parado | a filha não perde as dela enquanto espera; a mãe não mostra nada da filha |
| Guardar outro universo sem abrir | não mexe nas do aberto |

O cursor da mãe dá 400 na filha: a linha nova tem outra seed.

## Testes novos: reprovam quando deviam
- Crônica pela rota assíncrona: relógio com crônicas próprias reprova o caso `/worlds/create/async`.
- Invenção achada pelo número: esvaziar o tipo `design` reprova. Fato fora de ordem: tirar a busca de reserva do `FindFact` reprova.
- As três mutações sobreviviam na verificação de `111b6d5b`.

## Critérios do plano

| # | Resultado | Mutação que reprova |
|---|---|---|
| 1 | PASS | Esvaziar as técnicas |
| 2 | PASS | Ler poder ou doença do cenário |
| 3 | PASS | Tirar cada validação; trocar 404 por 400 |
| 4 | PASS | Uma versão só; divergir sempre ou nunca; tirar data, tamanho, lição ou participantes, um por vez |
| 5 | PASS | Tirar livro, crônica ou relato fora do cânone |
| 6 | PASS | Abrir as rotas sem token |
| 7 | PASS | Trocar as chaves nos dois sentidos; vazar o fato em `/history/beliefs` |
| 8 | PASS | Ignorar a seed do cursor; tirar o `DistinctBy`; tirar o id do desempate; mudar a ordem |
| 9 | PASS | Relógio com crônicas próprias; crônica de outro mundo; tirar a trava de cada uma das sete rotas do teste |
| 10 | PASS | Não auditar; auditar recusa; mexer no mundo ao ler |

Os critérios da issue também passam: A (técnica emergida achada, catálogo não lido, auditoria, 403), B (os documentos, a divergência, auditoria,
403, hash intacto) e C (rota própria, reflexão com par de mutação, hash intacto, crença sem a Verdade, `UPDATE` e `DELETE` recusados).

`FindFact` achou o mesmo que a busca antiga em 12.489 conferências. A exceção no portão do texto da crença vale só para `AdminHistory.cs`.

## Observações menores (não reprovam sozinhas)
- Dar crônicas próprias ao relógio de quem carrega um mundo ou troca de linha (`ClockFor`, em `Program.cs`) não reprova teste nenhum. É a linha do
  conflito da fusão. Funciona hoje, pela sonda acima.
- `GET /multiverse/timeline`, que veio da #690, devolve fatos com participantes e significância sem token nem auditoria. Não é desta entrega,
  mas é outra porta para a Verdade, e nem a #864 nem a #865 a citam.
- Cortar os anos da janela para `int` em `TopFacts` não reprova nada: os casos do teste passam por sorte com o número cortado.
- Tirar as conversas compartilhadas do mundo criado não reprovava nada em `111b6d5b`; não refiz essa mutação.
- Doença ou poder que some entre duas páginas, sendo o último visto, dá 400 com a explicação; o plano só cita outro mundo.
- O cursor usa só a seed: apagar um mundo e criar outro com a mesma seed o torna aceito (lido no código, não testado).
