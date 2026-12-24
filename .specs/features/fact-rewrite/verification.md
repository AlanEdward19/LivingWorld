# Verificação: reescrever um fato (issue #62, fatia D)

**Veredito: PASS** no commit `e2782a97c` (`feat/62-reescrever-fato`). Os critérios 1 a 5 foram conferidos a fundo em `87c0ef66`; o 6, em
`e2782a97c`, onde os testes de `FactRewriteTests` também passam. A segunda rodada está no fim.

## Primeira rodada, em `87c0ef66`

Rodado na ponta da fatia E, `1f561405`, que contém a D inteira; a D sozinha não foi compilada à parte. Verificador que não escreveu o código.
A suíte inteira e o `verify.sh` não foram rodados aqui: ficam com o CI.

- `bash scripts/build.sh`: sai 0.
- `FactRewrite|LineDiff` em integração: 12 de 12. As duas varreduras de `/admin` sem token de `AdminConsoleTests`: passam.
- Sondas próprias (P1 a P9), temporárias, fora do repositório.

### Reprovada antes, em `a86a60de`

Entre achar o fato e abrir a linha, o menu de mundos salvos podia abrir outro mundo. A sonda P3 acertou a brecha em 1 de 60 voltas: a resposta
foi 200 com um universo que já existia, e esse outro mundo é que passou a ser simulado. Corrigido em `2a61ae3e` (`Hold` antes de procurar o fato).
Depois do conserto, P3 em três rodadas de 200 voltas: nenhuma errada. Com o `Hold` tirado de novo, 8 erradas em 200.

## Critérios

| # | Critério | Prova do autor | Sonda | Resultado |
|---|---|---|---|---|
| 1 | começa antes do fato e não o tem | `Rewriting_a_fact_opens_a_line...`, `A_fact_at_the_very_hour...` | P2: fato na hora do instante, fato da própria filha e fato herdado da mãe | PASS |
| 2 | a mãe não muda | `Rewriting_a_fact...` (hash e bytes dos instantes) | P1: em disco, instantes, log de eventos e arquivo frio iguais depois de abrir, entrar e viver 40 dias na filha | PASS |
| 3 | gênese sobrevive a reabrir; salto comum não traz | `The_new_line_keeps_who_ordered_it...` | P4: registro sem o campo `Rewrite` abre igual | PASS |
| 4 | 404 e 409 sem abrir linha; menu não troca o mundo | `What_cannot_be_rewritten...`, `Another_save_cannot_be_opened...` | P3 (corrida), P9 (ocupado: 409, e a recusa solta o mundo) | PASS |
| 5 | 403 sem token, auditoria, autor só no console | `The_console_rewrites_and_lists...` | P5: 61 rotas GET fora de `/admin`, 732 respostas, nenhuma cita o autor | PASS |

"Ocupado: 409" ganhou teste do autor depois (`b0f618311`, `While_another_crossing_runs...`), que passa.

## Mutações

| Mutação | Morre em |
|---|---|
| aceitar qualquer instante como anterior ao fato | `What_cannot_be_rewritten...` |
| abrir em `FactMs` em vez de `FactMs - 1` | `A_fact_at_the_very_hour...` (na primeira rodada só morria num teste da E) |
| não gravar a gênese | dois testes da fatia |
| responder sem token | `The_console_rewrites_and_lists...` |
| não auditar | `The_console_rewrites_and_lists...` |
| ignorar `enter` e sempre entrar | dois testes da fatia |
| tirar o `Hold` | `Another_save_cannot_be_opened...` |

Nenhuma das sete sobrevive.

## Observações que não reprovam

- Corpo JSON malformado sem token responde 400, não 403: o ASP.NET lê o corpo antes da rota. `POST /admin/world/pause` já fazia igual, e a
  resposta não revela nada do mundo.
- Ao reescrever, de dentro de uma filha, um fato herdado, `ParentId` é a mãe (o instante é dela), mas `OrderedAtMs` é a data da filha, onde a
  ordem foi dada. O texto diz "que data era na mãe".
- Desempenho: nada entra no tick. A ordem não foi cronometrada; pelo código, é um `jump` mais uma busca nos fatos.

## Segunda rodada: a linha protegida (critério 6), em `e2782a97c`

- Testes do autor e sondas juntos: 37 de 37 (`FactRewrite`, `MultiverseServiceTests`, menu de mundos, Q1 a Q7). Antes do último conserto,
  `AdminConsoleTests` também passou, em `1b8333433`. Cliente, `test_multiverse_lines_695`: 14 de 14, e 15 com a sonda.
- **Reprovada antes, em `1b8333433`:** com o banco preso por outra conexão, apagar com `pinned=true` lançava erro e a marca se perdia; a
  coleta seguinte levava a linha (Q4). Em `e2782a97c` a marca volta, e a coleta não a leva.

| Ponto | Prova | Resultado |
|---|---|---|
| a coleta não leva a linha, nem depois de reabrir o servidor | `The_line_is_a_protected_mark...`, Q2 | PASS |
| recusada, a marca, a ficha no disco e o diário ficam iguais: aberta, com viajante, com filha, em uso | Q1 e Q3; o teste do autor cobre a aberta | PASS |
| as recusas por filha e por viajante valem depois de reabrir | Q1 | PASS |
| erro no disco não tira a marca | `The_line_is_a_protected_mark...`, Q4 | PASS |
| apagada, não reaparece no registro, nem depois de reabrir, nem com erro logo após sair do catálogo | Q2, Q7 | PASS |
| 403 sem token; sem o parâmetro, 409; pelo menu de mundos, 409 | `The_console_rewrites_and_lists...`, Q6 | PASS |
| linha comum e universo próprio como antes, com e sem o parâmetro | `MultiverseServiceTests`, Q5 | PASS |
| na tela, com viajante e marcada continua travada; quem só joga não vê o botão | teste do cliente; sonda do cliente | PASS |

| Mutação | Morre em |
|---|---|
| não nascer fixada; soltar a marca sem o parâmetro; a rota ignorar o parâmetro | testes do autor |
| não devolver a marca na recusa; não devolvê-la no erro | `The_line_is_a_protected_mark...` |
| cliente: marca com outra âncora libera; não mandar `pinned=true`; pergunta sem aviso; a marca volta a travar | teste do cliente |
| pular `HeldBy` no serviço | só na Q1: a biblioteca recusa do mesmo jeito, muda apenas o motivo mostrado |
| com `pinned=true`, a linha comum recusada sair marcada | só na Q5 |
| cliente: mostrar o botão a quem só joga | **sobrevive** ao teste do cliente; não a repeti com a minha sonda |

As do parâmetro, a de nascer fixada e as do cliente rodaram em `1b8333433`; esses trechos não mudaram depois. As três últimas são falta de teste, não defeito: o código está certo. Vale acrescentar ao menos a do botão.

- `?pinned=lixo` responde 400 mesmo sem token, como os outros parâmetros que não se convertem. Nada é apagado.
- No plano, o critério 6 ficou dentro da seção "Fatia E"; o lugar dele é em "Critérios".
