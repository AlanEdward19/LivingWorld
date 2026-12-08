# Portas e passos (#325, AD-284)

A porta é **estado do mundo**: aberta, fechada ou trancada, por porta e por cômodo. Quem a
fecha tem um porquê lido do estado (o banho, o deitar, a saída, o calor). O barulho
(`rhythm.noise`, [day-plan.md](day-plan.md)) passa pela porta aberta e é abafado pela fechada.
Os passos são uma fonte de barulho a mais. Não há um sistema de barulho paralelo: tudo passa por `Noise.cs`.

## Estado (`DoorLedger`, canônico)
- `WorldState.DoorStates` guarda só as portas **fora do estado de partida**. Os estados de
  partida vêm do dado (`doors.inner.start`, `doors.front.start`); a porta que volta ao de
  partida sai do livro. Sem bloco `doors`, ou sem nenhuma porta mexida, o livro é nulo: o mundo
  e o hash ficam iguais aos de antes. É salvo no snapshot e entra no hash.
- Cada marca guarda: o prédio, o andar, a aresta (`WallSegment` local), o estado, **quem**
  mudou, **por quê** (`privacy`, `awake`, `mate`, `cold`, `noise`, `night`, `empty`, `air`,
  `pass`), desde quando, e quem já bateu nela fechada (uma batida por fechamento).

## Quem fecha, abre e tranca (`Doors.cs`)
- **Uso privado** (`privacy.uses`: chuveiro, banheira, vaso, vômito): ao começar, fecha as portas
  do cômodo da peça, ou tranca com `privacy.lock`; ao acabar, abre as que ele fechou. Ninguém
  começa um uso privado com outra pessoa no cômodo. Quem está ali à toa (o corpo do NPC fica onde
  o último uso acabou) sai para o cômodo vizinho; #358: se quem chega está no crítico do que o uso
  atende (a bexiga abaixo de `below`), quem está num passatempo por vontade ali (a louça na pia do
  banheiro) larga e sai também. Quem usa algo por necessidade ou ordem, dorme ou é
  conduzido pelo jogador fica, e o uso espera ("Marina está no cômodo").
- **Deitar** (`bedroom`): quem deita fecha o quarto se há alguém acordado em casa
  (`closeIfAwake`), outra pessoa dormindo no quarto (`closeIfMate`, salvo acima de `hotAboveC`)
  ou se faz frio (abaixo de `coldBelowC`). Sozinho e sem frio, a porta fica aberta.
- **Barulho**: quem começa um uso ou uma conversa barulhenta, ou sai ou chega pela porta da rua,
  fecha antes a porta aberta do cômodo de quem dorme (`shutForNoise`).
- **Porta da rua** (`front`): o último a deitar tranca no escuro (`lockAtNight`). Quem sai
  destranca e deixa fechada; o último a sair tranca (`lockWhenEmpty`). Quem chega destranca.
  De dia, se alguém acordado está em casa e a temperatura passa de `airAboveC`, a porta fica
  aberta para arejar. Isso é olhado a cada `checkMin` no relógio, nunca por tick de NPC.
- **Passar**: quem atravessa uma porta fechada no caminho a abre. Fecha de novo atrás de si se
  alguém dorme ou está num uso privado num dos dois cômodos.

## O barulho pela porta (`Noise.Through`)
A conta de #283 contava uma parede (`wallDb`) por troca de cômodo na linha reta. Agora:
- cada troca vale a porta entre os dois cômodos: a aberta vale `openShare` (0,15) de parede, a
  fechada ou a falta de porta vale uma parede inteira;
- o som também **contorna** pelo caminho de portas da planta quando ele abafa menos que a reta.
  A TV da sala chega ao quarto pela porta aberta, e não pela parede da cozinha;
- a porta da rua aberta abafa o barulho de fora (`car`) da mesma forma (`Doors.Outer`).

Sem o bloco `doors`, a conta é a de antes (`Noise.Walls`).

## Passos (`noise.footsteps`, `Noise.Footsteps`)
Cada trajeto dentro de casa faz **um** barulho, ouvido do ponto do trajeto mais perto de cada
dorminhoco. Os pontos são a origem, as duas células de cada porta do caminho e o destino. Os
trajetos vêm de `ObjectUsage.Begin`, de `SleepPlace` e do passo livre do jogador (`Doors.Step`).

O volume é o seguinte:
- `db`;
- mais `hurryDb` com uma necessidade crítica;
- mais `nightDb` no escuro ou ao passar por um cômodo onde alguém dorme (negativo: pisa leve);
- mais (constituição − 50)/50 · `weightDb`;
- mais o piso (`floors.wood`/`stone`, pelo material da casa);
- mais `stairDb` quando o trajeto troca de andar.

O limiar e o sorteio são os de #283, com o sal `-f`. Quem acorda volta à cama e recomeça o
sono fundo (+`deepDb`), por isso as idas seguintes não o acordam de novo: não há ioiô.

## Consumidores
- **Sono**: o acordar por barulho (`InterruptedMs`) já existente.
- **Privacidade**: `ObjectUsage.Begin` recusa entrar no cômodo trancado ("está lá dentro com a
  porta fechada") e bate uma vez (evento `knock`, que faz barulho, e o texto `knocked` para o
  corpo conduzido). `SocialInteractions.Start` recusa puxar quem está trancado. O passo livre do
  jogador (`PlayerWalk`, `PlayerCommands.Walk`) recusa e bate pela mesma regra (`Doors.Barred`).
- **Visita**: na porta da rua aberta, a visita chama (`call`, 56 dB) em vez de tocar a campainha.
- **Refeição a dois**: quem vai comer espera o cônjuge terminar o uso em curso (o banho de porta
  trancada, a máquina de lavar) se ele acaba em até `waitMin` do hábito (`HomePlan.WaitingUntil`),
  e os dois começam juntos. Espera no máximo `waitMin` depois de a própria janela abrir; não espera
  quem já come (junta-se), quem adia num passatempo começado com a janela aberta (os dois se
  esperariam até a fome apertar) nem quando um sintoma (a náusea) impede um dos dois de comer.

O NPC e o corpo do jogador seguem a mesma regra: os ganchos ficam no motor, não no caminho de cada um.

## Cliente (contrato aditivo)
A planta interior (`InteriorSnapshot.doors`, omitida quando vazia) lista
`{floor, a, b, front, state: open|closed|locked, why?}` por porta. O cliente só desenha: quem
muda o estado é o motor.

## Números (14 dias, casal do sandbox, seeds 275/11/280)
Ver AD-284 em [decisions-log.md](../decisions-log.md) para os números antes/depois (acordares à
noite, violações de privacidade, horas de sono) e o custo por NPC-tick.
