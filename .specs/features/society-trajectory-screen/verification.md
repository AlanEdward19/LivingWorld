# Verificação independente: rota, leitura do log e tela da trajetória (issue #125, PR 1045)

Commit verificado: `c7dbdc21` (quarta rodada; reprovados antes: `eba1ff5f`, `fb88f2a0` e `7c7dc0cf`). O PR do motor tem verificador próprio.
A série `/indicators/history` está fora por escolha declarada e não contou.

## Veredito: PASS

O defeito da terceira rodada está corrigido e tem teste. Fica pendente o CI: o commit ainda não foi publicado.

De `7c7dc0cf` para cá só mudaram a consulta `FirstEventId` e um teste novo. Refiz as sondas e mutações ligadas a ela e os testes filtrados de
integração; o que vem da terceira rodada está marcado com (3ª), e da segunda com (2ª).

## Falhas encontradas nas rodadas anteriores

| Falha | Resultado | Evidência |
|---|---|---|
| Hora da separação some da linha derivada após o primeiro dia dela | corrigida | N9: `[171]` ao abrir e nos três dias seguintes; N5: `[12]` antes e depois do ruído gravado |
| O dia some durante o save diário | corrigida | N1: `[900001]` antes, durante, 3 s depois e no fim |
| Linha derivada mostra a história da mãe | corrigida | N2: `[900001, 900003]` antes e depois de gravar |
| Os quatro pontos da primeira rodada | corrigidos | (2ª) |

A correção: `FirstEventId` só olha `EventId > 0`, porque o resumo do ruído do dia é gravado com número 0. O teste novo é
`What_happened_at_the_very_hour_of_the_split_stays_in_the_derived_line_after_its_first_day`.

## Critérios do plano

| # | Critério | Resultado | Evidência |
|---|---|---|---|
| 1 | Gravado e memória juntos, com causa nos dois sentidos | PASS | N1; L1, L8, M15 e M17 morrem (3ª) |
| 2 | Relatos sem fato que a cidade não conta, nem marco | PASS | teste da rota |
| 3 | 403, 400 e 404 | PASS | teste da rota |
| 4 | Tipos pedidos e causas; na derivada, só o de antes da separação | PASS | N2, N4, N5, N7 e N9; V1 e L10 morrem |
| 5 | Ler não muda o hash | PASS | teste da rota |
| 6 a 9 | Tela: abertura, cadeia, textos, cidade absorvida | PASS | 8 testes (3ª) e mutações (2ª); cliente sem mudança desde então |

N4 cobre a filha gravada de novo na hora da separação; N7, a neta separada no mesmo instante, com causa atravessando três linhas.

## Mutações

- Desta rodada, mortas pelo teste novo: V1 volta do conserto (`!= null`); L10 hora da separação toda de fora, que antes sobrevivia.
- Mortas (3ª): L1 não espera o save; L2 só a linha aberta; L3 sem limite; L4 e L5 fronteira por um só dos dois números; L6 menor ou igual;
  L7 e L8 causas esquecidas; L11 hora da separação entra toda; L12 sempre o tronco; M5, M9, M15 e M17.
- Sobrevivem com o código certo hoje (observação, não reprovam): L9 neta no mesmo instante mantém o limite da filha; M8 verdade lida sem a trava;
  M11 nome interno no texto do relato; G15 nome reserva da outra cidade sem ligação (2ª). L13 não muda o resultado.

## Custo (3ª)

Um milhão de eventos, máquina dividida, três leituras: 1,4 a 2,1 s (167.360 lidos) e 3,0 a 3,7 s (223.776), sem regressão clara sobre a segunda
rodada. Não medi de novo: a mudança é só o filtro da consulta do primeiro evento.

## Gates

| Comando | Saída |
|---|---|
| `build.sh`, com o código limpo | 0 |
| Integração: `CityTrajectory`, `ApiContract`, `LineEventsTests`, `PositionalSnapshotPersistence` | 0 (38 testes) |
| Sondas N1, N2, N4, N5, N7 e N9 | 0 (6 testes) |
| `client-test.sh --filter test_society_window` | 0 (8 testes), em `7c7dc0cf`; cliente sem mudança |
| CI de `c7dbdc21` | **pendente**: o commit não foi publicado |
| CI de `fb88f2a0` | `gate` e `client` com sucesso; `integration` falhou só em `DeclaredNamesTests` |

O coordenador informa que `DeclaredNamesTests` falha na `main` (issue 1051); não conferi na `main`. `verify.sh`, integração e cliente inteiros
não rodaram aqui, a pedido dele. O FPS é medido por ele.
