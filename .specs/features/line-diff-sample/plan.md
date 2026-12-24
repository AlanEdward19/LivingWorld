# Comparar duas linhas pelos fatos (issue #62, fatia E) [Estado: Em rascunho]

## Problema

`GET /multiverse/diff` (#690) compara números, mostra o primeiro fato diferente e quem vive só de um lado. O console, que reescreve um fato e quer
saber no que deu, precisa ver **o que mais importa** entre tudo o que cada linha viveu sozinha.

## Fluxo

`GET /admin/diff?a=&b=&atMs=&take=` (novo). Sem `a`, vale o universo aberto. Devolve em `lines` a comparação do jogo e, em `inA` e `inB`, os fatos que
o outro lado não viveu: quantos são e os `take` mais marcantes, na mesma ordem de `/admin/events`.

## Decisões

| Ponto | Escolha | Descartado |
|---|---|---|
| Modo exato | não há um modo à parte: `total` diz quantos são, e com `take` maior que ele (teto 500) vem tudo | opção `exact=true`: dois jeitos de pedir a mesma lista |
| Mesmo fato | mesma hora, tipo e conteúdo, como na #690 | comparar por id: a contagem segue igual nas duas linhas e casaria fatos diferentes |
| Até quando | só o que os dois lados já viveram | contar o que um deles ainda não teve tempo de viver |
| Quem lê | só o console, com auditoria | aumentar a rota do jogo: entregaria a verdade a quem joga |
| Leitura | os mundos são montados fora do portão | dentro dele: pararia o mundo |

## Critérios

1. Cada lado traz os fatos que o outro não viveu, os mais marcantes primeiro, cortados em `take`, com o total certo.
2. O vivido antes da separação e o vivido igual na mesma hora não aparecem.
3. Comparar não muda o hash nem grava nada nos mundos.
4. Sem o token: 403; `take` fora de 1 a 500 ou falta de `b`: 400; universo desconhecido: 404. A leitura vai para a auditoria.
5. `/multiverse/diff` responde como antes e não traz o conteúdo dos fatos.

## Estado salvo e desempenho

Nada novo no mundo salvo e nada no tick. A comparação já lia todos os fatos para achar o primeiro diferente; agora guarda a lista em vez de só o
primeiro.
