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

- `PaceCost` é o que cada metro custa a mais, na raiz da velocidade; sem ele vale o ar empurrado, com o quadrado. `StrainPower` diz quão de repente pesa.
- Quem alcança mais sustenta o próprio teto por mais tempo. Nos exemplos, saciado e em chão firme, no tempo de quem joga: 60 a 90 s no passo de cruzeiro,
  12 a 20 s com o mundo quase parado, e por volta de três vezes isso com o poder dominado.
- O teto conta as formas que a pessoa sabe vestir: correr a 28 m/s é leve para quem pode 260.
- Ninguém passa do próprio teto: não há comando para forçar além dele. Quem insiste nele desmaia pela fome (`FaintHunger`).

## O mundo quase parado

É o degrau mais baixo de `time.scale`, até 1%. Zero não existe: o relógio é um só, e parado ele pararia também quem corre (ADR-0089). A 2%, uma gota leva
quase um minuto para cair. O degrau é uma velocidade: só chega lá quem tem teto para isso, e a fome cobra.
Exemplo: a forma `mundo-parado` do pacote `filho-do-poente`.

## O que o derruba ou segura

| Causa | Dado | Consequência |
|---|---|---|
| fome | `WeakHunger`, `FaintHunger` | corre menos; insistindo, desmaia |
| cansaço | `WeakSleep`, `SleepShare` | com pouco sono corre menos e gasta mais; correr dá sono |
| frio | `StiffBelowC`, `StiffSpanC`, `ColdDamage` | a sensação fora de casa tira velocidade; quem resiste àquele dano enrijece menos |
| curva | `TurnM`, `SkidDeg`, `FallDeg`, `SkidLoss` | derrapa e perde velocidade; se insiste, cai para onde ia |
| perder a corrida | nenhum: o embalo | a forma ou a energia acabou: freia em `StopM`; enfraquecido ou desmaiado, cai e se fere pela velocidade (`ScrapeShare`) |
| chão | `DayGrip` (o tempo do dia) e `TerrainGrip` | lama, neve e gelo encolhem a curva segura e alongam a freada; a rua calçada segura na lama |
| parada | `StopM` | em chão firme para nesta distância, por mais depressa que vá |
| parede e gente | `Players.Impact` | o choque da velocidade, nos dois |
| o poder | `Origins.Emitters`, `Origins.Weaknesses` | cada poder com o seu: ver [powers.md](powers.md) |

Os dois exemplos têm pontos fracos diferentes. Em `filho-do-poente`, o caco cala a corrida enquanto está perto. Em `doze-vidas`, o vidro dos caçadores corta
70% dela, também por 8 s depois do golpe. O NPC que descobre a fraqueza de alguém prefere o golpe que a explora (`PowerConduct`).

## A curva

O chão segura uma curva de raio `TurnM` no passo de quem corre, vezes a aderência: é a velocidade ao quadrado sobre o raio. O que passa disso soma em graus,
comando após comando, e some conforme ele anda; virar para o outro lado desfaz. Só conta a parte da velocidade acima da corrida de uma pessoa. A partir de `SkidDeg` ele derrapa; em
`FallDeg` está no limite, e só quem já derrapava e puxa mais uma vez cai. Voltar sobre os passos é freada.

## O que ele faz de verdade

A lentidão do mundo e a fome saem do que o corpo andou, não do que tentou: contra a parede, nada; raspando nela, só o eixo livre. As mãos rápidas
(`QuickHands`) só vêm com o poder em uso, e cada golpe ou guarda custa a fome daquele instante. Quem vai de carro não corre: nada disto vale até ele descer.

## O NPC

Antes de sair ele pesa a distância, a fome e o próprio medo de risco, e escolhe o passo que paga; sem como pagar, vai como qualquer pessoa. Quem é prudente
guarda `WeakHunger`; quem não teme nada abusa do chão e da fome e pode cair no caminho, pela mesma regra. Numa briga, a forma que só dá corrida não conta.

## Na pose do jogador

| Campo | O que é |
|---|---|
| `runFed`, `runHeldBy` | quanto da corrida sobra (0 a 1) e o que a segura: `hunger`, `tired`, `cold`, `weakness` ou `energy` |
| `runGrip` | a aderência, quando o chão não é firme |
| `runSkid` | quanto ele derrapa (1 = mais um puxão e cai) |
| `runCeiling` | quanto do próprio teto ele usa agora (0 a 1) |
| `runLeftS` | segundos de quem joga até a fome derrubá-lo, já contando que ele perde velocidade |

Todos ausentes quando não valem. A tela mostra a velocidade, a barra do teto, o fôlego em segundos de quem joga e o aviso com o porquê (`speed_gauge.gd`,
`speed_feel.gd`).
