# O que o frio e o calor fazem com o mundo (#1369)

Todo disparo tem um tipo de dano, que é uma palavra livre do dado (`combat.beam:calor:…`, `combat.burst:frio:…`). Além de ferir, alguns tipos
mudam o mundo. A regra está em `ElementRules` (`PlayerRules.Elements`) e vale para qualquer poder de qualquer pessoa, criado no criador ou num
pacote, em qualquer mundo, inclusive nos já salvos: sem `Elements` no dado valem os números padrão. Quem a pessoa é não entra na conta.

| Tipo | Onde toca | O que acontece |
|---|---|---|
| `Cold` (`frio`, `gelo`) | fogo | perde força e pode apagar (`QuenchPmPerDamage`) |
| | lavoura | morre a parte do campo coberta (`BlightPmPerDamage`) |
| | chão ou água | gelo que escorrega, segura quem anda sobre a água e derrete com o calor do dia (`IceSecondsPerDamage`) |
| | pessoa | fica presa por um tempo que cresce se o sopro continua, até 12 s (`HoldSecondsPerDamage`) |
| | pessoa presa que força | de pé, levanta a guarda (não esquiva); andar contra o gelo tira mais `StrugglePerSecond` segundos por segundo, vezes a força dela (¼ a 10), e cansa (`StruggleEffort`). Sem saúde, descanso ou fôlego, só espera |
| | pessoa presa com calor | o próprio disparo quente, ou o que a atinge, derrete o que o mesmo dano de frio prenderia |
| `Hot` (`calor`, `fogo`) | chão | queimadura por `ScorchHours`; derrete o gelo dali |
| | lavoura verde | torra no ponto do feixe; a madura pega fogo |
| | prédio, mata, lavoura madura | incêndio de verdade, que se espalha com o vento (`Fire.Igniting`) |
| `Cuts` (`calor`, só em feixe) | adulto já ferido | pode perder um braço ou uma perna |

A regra do gelo é a mesma para todos: quem um jogador conduz força andando e vê na tela quanto falta; quem ninguém conduz começa a forçar na hora, e o tempo já sai descontado.

## O membro perdido

- Só em quem tem 18 anos ou mais, só com a saúde em `CutBelowHealth` ou menos. A chance é `CutChance` a cada `CutPerHarm` pontos feridos, com o RNG do mundo.
- É para sempre: sem um braço, a pessoa trabalha e ergue menos; sem uma perna, anda mais devagar. É o mesmo dano de corpo do preço dos poderes
  ([power-toll.md](power-toll.md)), com os ids `arm` e `leg`.
- Quem perdeu lembra quem foi. O crime, as testemunhas e a fama seguem o caminho de qualquer ferimento.
- O cliente recebe `NpcObservable.missing` e tira a parte do boneco. Não há sangue nem ferida: o calor já a fechou. Na perna entra uma de madeira.

## As marcas no chão

`WorldState.GroundMarks` guarda no máximo 60 marcas, com centro, raio e prazo. O mesmo lugar atingido outra vez renova a marca. De hora em hora sai o
que venceu. Um mundo salvo antes disto abre sem marcas. Para o cliente elas vêm na lista `fires`, com id negativo, `kind` `ice` ou `scorch` e calor zero;
`ground_marks.gd` as desenha numa chamada só.

## Câmera lenta: `time.focus:<% do mundo>[:<energia/s>]`

Quem tem o poder dá um toque em **F** (segurar F concentra energia; a tecla muda nas opções) e o mundo passa a andar àquela porcentagem; a mesma tecla devolve o tempo. Gasta energia enquanto
dura e se desliga sozinha sem ela, quando o jogador larga o corpo ou quando entra outra pessoa. É o mesmo relógio da corrida ([impact-and-speed.md](impact-and-speed.md), ADR-0089): vale o mais lento dos dois pedidos, e com mais
de um jogador no mundo o tempo é o de todos, sem câmera lenta. Voando sem ela o mundo não desce de 40%, para o voo se sentir rápido.

## A ponta do voo: `movement.ascend:<m>:<m/s>:<energia/s>:<ponta m/s>`

O quarto número é a velocidade de quem voa com a corrida ligada (Shift duas vezes, no ar). Acima de 343 m/s o estouro sônico é o mesmo da corrida no chão.

## Limites

- Prédio de pedra não derrete e objeto solto não congela.
- O NPC com o poder causa os mesmos efeitos, mas ainda não escolhe usar o frio para apagar um incêndio.
