# Verificação: comparar duas linhas pelos fatos (issue #62, fatia E)

**Veredito: PASS** no commit `1f561405` (ponta de `feat/62-comparar-linhas`, com a fatia D dentro).

Verificador que não escreveu o código. A suíte inteira e o `verify.sh` não foram rodados aqui: ficam com o CI.

- `bash scripts/build.sh`: sai 0.
- `FactRewrite|LineDiff` em integração: 12 de 12.
- Sondas próprias (P5 a P9), temporárias, fora do repositório.

## Primeira rodada: faltava prova em `ef55f88c`

O comportamento estava certo, mas duas mutações sobreviviam: tirar o teto de `take` e contar o que só uma linha teve tempo de viver. Os
testes entraram em `df03b126`, e as duas agora morrem.

## Critérios

| # | Critério | Prova do autor | Sonda | Resultado |
|---|---|---|---|---|
| 1 | fatos só de um lado, mais marcantes primeiro, corte e total | `The_console_gets_a_sample...` | P6: 31 fatos com empates; `take=12` traz os 12 primeiros da lista inteira e o mesmo total | PASS |
| 2 | nada de antes da separação nem do vivido igual | `The_console_gets_a_sample...`, `What_only_the_older_line...` | P6: linha contra ela mesma dá 0 e 0; P8: `a` em 77 h e `b` em 72 h, o fato do intervalo não conta | PASS |
| 3 | não muda o hash nem grava | `The_console_gets_a_sample...` (hash) | P9: arquivos da pasta de mundos iguais em bytes antes e depois, exceto o `-shm` do SQLite, não comparado | PASS |
| 4 | 403, 400, 404 e auditoria | `Only_the_console_reads_the_sample...` | P5: `take` 0, -1 e 501 dão 400; 1 e 500 dão 200; sem `b` 400; `a` ou `b` desconhecido 404 | PASS |
| 5 | `/multiverse/diff` como antes, sem o conteúdo | os três testes da #690 e `Only_the_console_reads...` | contrato da rota sem linha removida; P5 não achou o conteúdo do fato em nenhuma rota GET fora de `/admin` | PASS |

Universos sem raiz comum (P6): `sharedUntilMs` nulo, zero fatos dos dois lados, os números continuam.

## Mutações

| Mutação | Morre em |
|---|---|
| ordem cronológica em vez da marcante | `The_console_gets_a_sample...` |
| total contado depois do corte | `The_console_gets_a_sample...` |
| não descontar o vivido igual | `The_console_gets_a_sample...` |
| não descontar o vivido antes da separação | `The_console_gets_a_sample...` |
| contar além da hora comum | `What_only_the_older_line...` |
| não auditar | `Only_the_console_reads_the_sample...` |
| responder sem token | `Only_the_console_reads_the_sample...` |
| tirar o teto de `take` | `Only_the_console_reads_the_sample...` |

Nenhuma das oito sobrevive.

## Desempenho

Nada no tick. Com 100 mil fatos só de um lado, montar e ordenar a lista levou de 46 a 58 ms, com a máquina carregada e fora do portão. O tempo
de antes, que achava só o primeiro fato, não foi medido.

## Observação que não reprova

- `b` ou `take` que não se convertem (`b=lixo`, `take=abc`) respondem 400 mesmo sem token, porque o ASP.NET lê os parâmetros antes da rota.
  `/admin/events` já fazia igual, e a resposta não revela nada do mundo.
