# O teto e os pontos fracos de quem corre (#1361)

Continuação de [impact-and-speed.md](impact-and-speed.md). Tudo é campo de `Players.Fast`, ausente por padrão (mesmo mundo, mesmo save), e vale igual para
jogador e NPC. Código: `Players/HighSpeed.cs`. Testes: `HighSpeedLimitsTests`, `HeroPacksTests`.

## O teto de cada um

A velocidade do token `movement.sprint` é a do poder; a da pessoa sai dela.

| Campo | Efeito |
|---|---|
| `CeilingSpread` | quanto o teto foge da velocidade do poder, para mais ou para menos: nasce com a pessoa, da semente do mundo |
| `CeilingGain` | quanto o domínio inteiro do poder (uso e treino) soma ao teto |
| `Strain` | quantas vezes a mais a corrida custa no próprio teto; a 80% dele, um quarto disso; na metade, quase nada |

- Quem alcança N vezes mais sustenta o próprio teto N vezes mais tempo.
- O teto conta as formas que a pessoa sabe vestir: correr a 28 m/s é leve para quem pode 260.
- Ninguém passa do próprio teto: não há comando para forçar além dele. Quem insiste nele desmaia pela fome (`FaintHunger`).

## O mundo quase parado

É o degrau mais baixo de `time.scale`, até 1%. Zero não existe: o relógio é um só, e parado ele pararia também quem corre (ADR-0089). A 2%, uma gota leva
quase um minuto para cair. O degrau é uma velocidade: só chega lá quem tem teto para isso, e a fome cobra o ar empurrado, com o quadrado da velocidade.
Exemplo: a forma `mundo-parado` do pacote `filho-do-poente`.

## O que o derruba ou segura

| Causa | Dado | Consequência |
|---|---|---|
| fome | `WeakHunger`, `FaintHunger` | corre menos; insistindo, desmaia |
| frio | `StiffBelowC`, `StiffSpanC`, `ColdDamage` | a sensação fora de casa tira velocidade; quem resiste àquele dano enrijece menos |
| curva | `TurnDeg` | virou de uma vez mais que isto: cai para onde ia, com a velocidade que tinha |
| chão | o tempo do dia e `TerrainGrip` | lama, neve e gelo encolhem a curva segura e alongam a freada; a rua calçada segura na lama |
| parada | `StopM` | em chão firme para nesta distância, por mais depressa que vá |
| parede e gente | `Players.Impact` | o choque da velocidade, nos dois |
| o poder | `Origins.Emitters`, `Origins.Weaknesses` | cada poder com o seu: ver [powers.md](powers.md) |

Os dois exemplos têm pontos fracos diferentes. Em `filho-do-poente`, o caco cala a corrida enquanto está perto. Em `doze-vidas`, o vidro dos caçadores corta
70% dela, também por 8 s depois do golpe. O NPC que descobre a fraqueza de alguém prefere o golpe que a explora (`PowerConduct`).

O NPC que viaja conhece o chão: corre o que a aderência deixa e não escorrega.

## Na pose do jogador

| Campo | O que é |
|---|---|
| `runFed`, `runHeldBy` | quanto da corrida sobra (0 a 1) e o que a segura: `hunger`, `cold`, `weakness` ou `energy` |
| `runGrip` | a aderência, quando o chão não é firme |
| `runCeiling` | quanto do próprio teto ele usa agora (0 a 1) |
| `runLeftS` | segundos de mundo até a fome derrubá-lo neste passo |

Todos ausentes quando não valem. A tela mostra a velocidade, a barra do teto, o fôlego em segundos de quem joga e o aviso com o porquê (`speed_gauge.gd`,
`speed_feel.gd`).
