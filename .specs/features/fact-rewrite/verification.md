# Verificação: reescrever um fato (issue #62, fatia D)

**Veredito: PASS** no commit `87c0ef66` (ponta de `feat/62-reescrever-fato`).

Rodado na ponta da fatia E, `1f561405`, que contém a D inteira; a D sozinha não foi compilada à parte. Verificador que não escreveu o código.
A suíte inteira e o `verify.sh` não foram rodados aqui: ficam com o CI.

- `bash scripts/build.sh`: sai 0.
- `FactRewrite|LineDiff` em integração: 12 de 12. As duas varreduras de `/admin` sem token de `AdminConsoleTests`: passam.
- Sondas próprias (P1 a P9), temporárias, fora do repositório.

## Primeira rodada: reprovada em `a86a60de`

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

"Ocupado: 409" não tem teste do autor em `Rewrite`; a prova é a sonda P9.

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
