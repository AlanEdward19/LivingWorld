# Deitar de pijama, o frio em toda saída, lavar o que falta e o sono primeiro (#384, #388, #389, #396)

Parte de [clothes.md](clothes.md); continua [clothes-layers.md](clothes-layers.md) (AD-310). Regras iguais para NPC e
corpo do jogador no livre-arbítrio, por dado (AD-311, AD-312).

## Quem deita troca de roupa antes (#384, AD-311)
- **O pijama do cesto ainda se veste**: `rewearUpTo` no tipo (o `sleep`: 2). Sem um limpo, o menos usado do cesto
  abaixo dessa sujeira vai para a cama (o de ontem, mais uma noite); acima, não. O loader o recusa na peça de cima.
- **Sem troca sem fim**: quem veste uma peça suja não a troca por outra do cesto do mesmo tipo (`NeedsChange`).
- **A lavagem do fim da tarde deixa o último de fora**: o último pijama do dono que ainda se veste fica fora da
  máquina se ele deita antes de secar (`BedBefore`, a mesma previsão de cama do #359, mais o sono que ele terá até
  secar, #961: o vigia que deita à tarde antes do turno); de manhã lava. A previsão tira `laundry.bedSlackPts` (8) do
  sono: o que o resto do dia ainda cansa (#150).
- **A previsão de cama lê o hábito circular**: `PersonRhythm.BedMin` é negativo antes da meia-noite; `Asleep` o
  normaliza para o dia (antes a cama das 21 h caía no dia anterior e a previsão não a via; vale também para o agasalho).
- **A febre que pede cama** (`BodySymptoms.WantsRest`) pede o pijama como a noite (`Wanted`); quem deita por ela
  troca antes (`OnWake`, NPC e jogador).
- **O guarda-roupa ocupado**: na hora de deitar, com o cônjuge se trocando, a pessoa espera a vez à toa
  (`Wardrobe.WaitsToDress`, como o vaso do #301) em vez de deitar de roupa do dia; o jogador também espera.
- **O cochilo não troca**: o sono acima da linha da cama (`bed.neverAbove`) não pede o pijama (`Rhythm.WantsBed`).

Medida (`BedClothes384Tests`, 14 d, sementes 275/11/280): deitadas na cama de roupa do dia 35 na main (as três
juntas) → 0/0/0 (sem `rewearUpTo`: 4/6/9); cochilos de dia de roupa do dia 2/1/1 (de 7/9/15). `Coat359` da 275
sozinha: o agasalho vestido sujo de vez 10,5% → 2,8% (a noite em que se deitava sem trocar era a que não o lavava).

## O frio vale em toda saída (#388, AD-312)
- **O destino conta**: `Wardrobe.Door(…, to)` e `Outing(…, to)` olham a soleira de casa e a célula do destino (a
  porta do vizinho na visita, o mercado, a loja, o posto do empregador, o destino da viagem a pé), agora e até a
  volta; o tempo muda de uma célula para outra do bairro (a soleira do vizinho chega a 2–5 °C mais fria).
- **Toda saída do prédio**: o passo à toa que cruza a porta para a rua (`MoveOneAmbientStep`) e a ida à rua falar com
  alguém (`SocialInteractions`) passam pela porta como a viagem.
- **O que trouxe fica**: fora de casa o agasalho fica no corpo (não há onde pendurar); na volta da visita ele vem junto.
- **Sem agasalho, fica no abrigo**: o passo à toa que sai de baixo de um teto (o mercado, a loja, a casa) para a rua
  no frio, agora ou na previsão da porta (`layers.lookAheadHours`), sem o agasalho por cima, não é dado
  (`Wardrobe.StaysInFromCold`); a volta para casa é uma viagem e passa pela porta.
- **Esfriando na rua, volta**: quem tem agasalho e está na rua sem ele, com o frio agora ou na previsão, é chamado
  para casa como o cuidado do corpo (`Wardrobe.ColdCallsHome` em `CareCallsHome` e no `OnWake`).

Medida (`ColdExit388Tests`, 14 d, as 8 sementes da AD-310): amostras de 10 min no frio fora de casa sem agasalho,
entre quem tem um, 13 na main → 0; sem nenhum (o gasto na lavagem, o novo encomendado chega no dia seguinte) 3, na
123. Controle: dia ameno (`coldBelowC` −30), ninguém leva agasalho.

## Lavar a peça que vai faltar (#389, AD-312)
- **A peça necessária**: `laundry.needAheadHours` (24). `Wardrobe.Needed`: na casa, o último agasalho do dono no
  cesto com frio previsto acordado nesse prazo, e a roupa do turno que sai no prazo sem outra limpa; só conta se a
  lavagem de agora seca antes (o agasalho, antes do frio acordado; a do turno, antes da janela `shiftLeadMin`).
- **Lava por ela**: a cláusula `needed` do plano do dia (passatempo `laundry-needed`, peso 40, depois da sessão) e a
  lavagem antes de deitar (`WashOuterNext`); na máquina a peça necessária entra primeiro (passada 0).
- **O custo**: o uso de sempre da máquina (15 min) ou do tanque; nada de lavar de graça.

Medida (`NeededWash389Tests`, 14 d, 8 sementes): dias com o único agasalho no cesto quando a pessoa precisou dele
(saiu dele sujo, ou estava na rua no frio com ele no cesto) 127 → 43 (Dona Lúcia na 275: 4 → 0); dos que moram sós
(Seu Tomás, Seu Joaquim) 62 → 24; lavagens 373 → 374. Controle: com roupa sobrando, não lava antes (até +2%).
Exausto (`CriticalNeeds.below.sleep`), deita sem lavar: a lavagem fica para a manhã. Na hora da cama, a peça que
lavada ao acordar ainda fica pronta a tempo (`Needed` com a lavagem na hora de acordar) também espera a manhã.

## O sono vence a rotina da noite (#396, AD-311)
- **Exausto, só o vital**: com o sono abaixo de `below.sleep`, só o crítico de `NeedCritical.sleepFirst` (bexiga,
  fome, sede) reabre a vigília (`OnWake`) ou interrompe a ida à cama (`InterruptLong`); a higiene, a roupa, o
  passatempo e a lavagem esperam a manhã. Dormindo, só o da lista acorda (a higiene baixa não tira ninguém da cama).
- **A rotina da noite tem fim**: no escuro, passados `bedtime.routineMin` (180) da hora de deitar da pessoa (o hábito,
  ou a do dado), antes da hora de acordar dela e sem ter deitado ainda nesta noite, vale o mesmo, e a rotina de antes da cama (`bedtime.before`) não começa outro cuidado.
- **Na cama, a procura é a do corpo**: indo deitar, o cuidado que se procura é o de `seek` e o de `before`.

- **O pijama ainda vem**: passada a rotina, a troca para o pijama (`TryDress`) segue antes da cama.
- **O banho antes do pijama** (`moments.showerFirst`): indo deitar com a higiene abaixo de `bedtime.before.hygiene` e um
  banho em casa (`freshAfter`), o pijama espera o banho (o banheiro ocupado: espera a vez, NPC e jogador); sem o banho, o
  pijama vem (`TryDress(forBed)`). Controle (`NightShiftSleep387Tests`): sem o dado, pijama-banho-pijama (2 trocas); com ele, 1.

Medida (`SleepFirst396Tests`, o mundo do `Careers263`, 5 dias de hora em hora): o Seu Joaquim que lavou roupa à
meia-noite dormia 10 h com 40 h seguidas acordado (antes da AD-322, 7 h e a demissão), e o aviso da multa saía do
livro; com a regra, 27 h de sono, a maior vigília 20 h, segue no emprego, e os avisos da conta ficam no livro (`Careers263Tests`).

**#404 / #397 (extensão da AD-311)**: quem dorme sem ter descansado segue pela regra do exausto (o trecho de sono da ação
acaba, o sono não: só o vital de `sleepFirst` o levanta); quem levantou de madrugada volta à cama sem refazer a rotina
de antes de deitar (`CriticalNeeds.BackToBed`). A casa sem o que comer (menos de 1/4 de dia) compra antes do cuidado que
pode esperar e antes da cama (`Shopping.groceries.hungryBelow`, 45: `Groceries.ShopsFirst`; a ida e a entrega não ficam
presas pelo sono; a compra urgente de quem deita vira sono, não "à toa"). De cama pela doença, o que `wake.night`
atende (água, lanche, pelo uso curto) ainda se atende antes de deitar. A louça espera a comida pronta feita há menos de
`readyWithinMin` (90). Medida (`HungryEmptyPantry404Tests`, vizinhos, seed 263, 6 dias de hora em hora, Seu Joaquim):
sono 33 h -> 38 h (sem `sleepFirst`, 16 h), fome a 0 por 11 h -> 0, desmaios 3 -> 0; a maior vigília seguia em 20 h.
**#412** (`bedtime.chain`): de hora em hora cada cuidado de minutos ocupava uma hora e a rotina levava 4 a 5 h. Agora o seguinte
começa quando o anterior acabou, dentro da mesma hora (`ObjectUsage.FollowOn`, só para quem quer a cama); o passo fino não muda. No
mesmo mundo, em 4 sementes (`BedtimeChain412Tests`), a maior vigília do Seu Joaquim cai de 20–23 h para 16–18 h, e o sono sobe para 49 h.
**#922**: quem começa na mesma hora cheia tem o corpo ainda na entrada da casa, e o banheiro trancado parecia vazio. Agora a vez
da pessoa vem quando acaba o uso em curso do outro no cômodo (`Doors.TurnMs`): ninguém divide o uso privado, e ninguém muda de plano.
**#475**: a mesma ida já com menos de `firstBelowDays` (1) dia de comida ([meal-routine](meal-routine.md)); quem espera o
outro para o carinho na cama olha de novo no fim de `bedtime.waitMin` (antes, com o sono além da linha, uma hora depois).
