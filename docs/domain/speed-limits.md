# O teto e os pontos fracos de quem corre (#1361)

Continuação de [impact-and-speed.md](impact-and-speed.md); o que a corrida faz aos outros e ao corpo: [speed-consequences.md](speed-consequences.md). Tudo é campo de `Players.Fast`, com o padrão de `FastBodyRules.NewWorld` em todo mundo novo (#1383), e vale igual para
jogador e NPC. Código: `Players/HighSpeed.cs`. Testes: `HighSpeedLimitsTests`, `HeroPacksTests`.

## O teto de cada um

A velocidade do token `movement.sprint` é a do poder; a da pessoa sai dela.

| Campo | Efeito |
|---|---|
| `CeilingSpread` | quanto o teto foge da velocidade do poder, para mais ou para menos: nasce com a pessoa, da semente do mundo |
| `CeilingGain` | quanto o domínio inteiro do poder (uso e treino) soma ao teto |
| `Strain` | quantas vezes a mais a corrida custa no próprio teto; a 80% dele, um quarto disso; na metade, quase nada |

- `PaceCost` é o que cada metro custa a mais, na raiz da velocidade; sem ele vale o ar empurrado, com o quadrado. `StrainPower` diz quão de repente pesa.
- Quem alcança mais sustenta o próprio teto por mais tempo. Nos exemplos, saciado e em chão firme, a toda: 12 a 20 s de quem joga, e mais com o poder dominado.
- Mais rápido custa sempre mais, por segundo e por metro: nenhum pacote pode ter uma corrida maior que saia mais barata que uma menor (`RunBreath1361Tests` varre todos).
- O teto conta as formas que a pessoa sabe vestir: correr a 28 m/s é leve para quem pode 260.
- Só passa do próprio teto quem força o corpo, e ele cobra ([além do limite](speed-consequences.md)). Quem insiste nele desmaia pela fome (`FaintHunger`).

## Correr, com ou sem forma

A origem do poder diz se é preciso virar outra coisa. A corrida escrita nos efeitos do poder é do corpo: basta segurar a tecla de correr (`filho-do-poente`). Escrita numa
forma, só vale com ela (`doze-vidas`, em que quem corre é o objeto). Um corpo pode ter duas corridas, uma de graça e outra que gasta energia: vale a mais rápida que a energia
paga, e sem ela o corpo desce aos poucos até a outra. No mesmo corpo, a corrida mais rápida nunca gasta menos energia que a mais lenta.

O comando de andar diz a intenção em `pace`: `0` é a corrida de qualquer pessoa, mesmo em quem tem o poder; de 1 a 100, quanto do poder. Sem o campo (cliente antigo), a
corrida é o poder inteiro. O NPC corre como gente e só usa o poder quando a conta da viagem vale.

## O fôlego (`Energy.Breath`)

Quem corre pode ter fôlego em vez de uma reserva que se carrega: `{Max, SpendPerSecond, StillPerSecond, WalkPerSecond}`. `SpendPerSecond` cai por segundo a toda, com a velocidade e o esforço; os outros dois
devolvem por segundo, parado e andando, e nada volta em supervelocidade. Fome, sono e frio pioram a volta. Perto do fim a corrida perde força até a de uma pessoa. Quem não
declara `ChargePerSecond` não tem o que carregar: a carga é recusada, e a tela não a mostra.

`RampS` é a arrancada: em quantos segundos de mundo a corrida fica 2,7 vezes mais rápida, a partir da de uma pessoa, sem salto. O teto e o domínio de cada um a encurtam; a ida
do NPC conta esse tempo. Ausente, a velocidade inteira vem de uma vez. Vai até 10. Voando é a mesma curva, a partir do voo de quem não corre: decolar
e pousar correndo não mudam a velocidade, e soltar a corrida no ar é uma descida.

## O mundo quase parado

Em qualquer mundo, quem corre se vê a velocidade dele vezes a escala, e essa conta só sobe: entre dois degraus o mundo fica N vezes mais lento com N em linha reta, e o degrau
que faria a conta cair vale só até onde ela ainda sobe 5%. Vale para o dado de qualquer poder. Assim, 1% pede muita velocidade: a 260 m/s, 7% dá 18 m/s na tela.

O mundo nunca para: o relógio é um só, e parado ele pararia também quem corre (ADR-0089). O mais lento é 0,5%, uma gota leva minutos para cair. O jogador
que segura a corrida por poder tem a conta dele: [a supervelocidade segurada](speed-consequences.md).

## O que o derruba ou segura

| Causa | Dado | Consequência |
|---|---|---|
| fome | `HungerShare`, `WeakHunger`, `FaintHunger` | alimentado, quem acaba primeiro é o fôlego; com fome corre menos, é avisado e, insistindo, desmaia |
| cansaço | `WeakSleep`, `SleepShare` | com pouco sono corre menos e gasta mais; correr dá sono |
| frio | `StiffBelowC`, `StiffSpanC`, `ColdDamage` | a sensação na rua, ou a da casa sem lenha, menos o que a roupa de inverno segura, tira velocidade; quem resiste àquele dano enrijece menos |
| curva | `TurnM`, `SkidDeg`, `FallDeg`, `SkidLoss` | derrapa e perde velocidade; se insiste, cai para onde ia |
| perder a corrida | nenhum: o embalo | a forma acabou: freia em `StopM`; a energia: desce até a corrida que não a gasta; enfraquecido ou desmaiado, cai e se fere pela velocidade (`ScrapeShare`) |
| chão | `DayGrip` (o tempo do dia) e `TerrainGrip` | lama, neve e gelo encolhem a curva segura e alongam a freada; a rua calçada segura na lama |
| parada | `StopM` | em chão firme para nesta distância, por mais depressa que vá |
| parede e gente | `Players.Impact` | o choque do que ele [não segurou a tempo](speed-consequences.md), nos dois; a borda do mapa só o para |
| o poder | `Origins.Emitters`, `Origins.Weaknesses` | cada poder com o seu: ver [powers.md](powers.md) |

Os dois exemplos têm pontos fracos diferentes. Em `filho-do-poente`, o caco cala a corrida enquanto está perto. Em `doze-vidas`, o vidro dos caçadores corta
70% dela, também por 8 s depois do golpe. O NPC que descobre a fraqueza de alguém prefere o golpe que a explora (`PowerConduct`).

## A curva

O chão segura uma curva de raio `TurnM` no passo de quem corre, vezes a aderência: é a velocidade ao quadrado sobre o raio. O que passa disso soma em graus,
comando após comando, e some conforme ele anda; virar para o outro lado desfaz. Só conta a parte da velocidade acima da corrida de uma pessoa. A partir de `SkidDeg` ele derrapa; em
`FallDeg` está no limite, e só quem já derrapava e puxa mais uma vez cai. Voltar sobre os passos é freada.

## Por cima da água e parede acima

Só a velocidade segura o corpo ali (`PowerMobility.Surfaces.cs`), pelo peso com o que ele leva, pela gravidade do mundo e pelo atrito. O pé que bate na água iguala o peso perto de
30 m/s num adulto; mais devagar ele vadeia, e quem solta a corrida no meio afunda (`agua`) e sai pela margem. O mar fundo barra quem anda, nunca quem vem a essa velocidade (`Skims`), e não é parede: ninguém bate nele. Pular contra a parede vira metade do embalo para cima: ou acaba de
pé no telhado, ou cai da altura a que chegou (`parede`). Sem o pulo, bate. Do telhado sai caindo (`telhado`): correndo, com o embalo; andando, pendura-se antes e se fere
menos. A ida do NPC cruza a água pela mesma conta.

## O que ele faz de verdade

A lentidão do mundo e a fome saem do que o corpo andou, não do que tentou: contra a parede, nada; raspando nela, só o eixo livre. As mãos rápidas
(`QuickHands`) só vêm com o poder em uso, e cada golpe ou guarda custa a fome daquele instante. Quem vai de carro não corre: nada disto vale até ele descer.

## O NPC

Antes de sair ele pesa a distância, a fome e o próprio medo de risco, e escolhe o passo que paga; sem como pagar, vai como qualquer pessoa. Quem é prudente
guarda `WeakHunger`; quem não teme nada abusa do chão e da fome e pode cair no caminho, pela mesma regra. Numa briga, a forma que só dá corrida não conta.

## Na pose do jogador

| Campo | O que é |
|---|---|
| `runFed`, `runHeldBy` | quanto da corrida sobra (0 a 1) e o que a segura: `hunger`, `tired`, `cold`, `weakness`, `breath` ou `energy` |
| `runGrip` | a aderência, quando o chão não é firme |
| `runSkid` | quanto ele derrapa (1 = mais um puxão e cai) |
| `runCeiling` | quanto do próprio teto ele usa agora (0 a 1) |
| `runLeftS` | segundos de quem joga até o fôlego faltar ou a fome derrubá-lo, já contando que ele perde velocidade |
| `breath` | o fôlego (0 a 1); ausente em quem não o gasta |

Todos ausentes quando não valem. A tela mostra a velocidade, a barra do teto, o fôlego em segundos de quem joga e o aviso com o porquê (`speed_gauge.gd`, `speed_feel.gd`).
